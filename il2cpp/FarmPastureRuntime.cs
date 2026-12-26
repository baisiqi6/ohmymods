using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;
#if ANDROID
using Il2Cpp;
#endif

namespace KingdomEnhancedMod;

internal static class FarmPastureRuntime
{
    private const FarmSpecialistKind KeeperKind = FarmSpecialistKind.PastureKeeper;
    private const FarmSpecialistKind GroomKind = FarmSpecialistKind.PastureGroom;
    private const float ToolMatchDistance = 1f;

    private sealed class Slot
    {
        internal Farmhouse Farm;
        internal int FarmKey;
        internal FarmPastureSite Site;
        internal bool Seen;
        internal PaymentPoint Build, Rebuy;
        internal GameObject PenRoot;
        internal SpriteRenderer Sign;
        internal bool SignSelected, SignInWind;
        internal CustomShopLighting SignLight, PenLight;
        internal FarmPastureCycle Cycle;
        internal FarmPastureVisuals.View View;
        internal FarmPastureRecord Record;
        internal Farmer Keeper, Groom;
        internal bool KeeperAtWork, GroomAtWork;
        internal float? KeeperLeisureCenter, GroomLeisureCenter;
        internal PastureKeeperLeisureState KeeperLeisure;
        internal PastureGroomLeisureState GroomLeisure;
        internal byte LastKeeperFrame, GroomAttackCounter;
        internal bool HasKeeperPose, LastKeeperFacingRight, HasGroomPose, LastGroomFacingRight,
            LastGroomAtWork, LastGroomMoving, LastGroomReadyAttack, LastGroomCarrying;
        internal float LastKeeperX, LastKeeperY, LastGroomX, LastGroomY;
    }

    private sealed class PaymentPoint
    {
        internal readonly Slot Slot;
        internal readonly bool Rebuy;
        internal readonly int FarmKey;
        internal readonly FarmPastureSite Site;
        internal readonly FarmPasturePayment Payment = new();
        internal GameObject Root;
        internal NetworkPostbox Postbox;
        internal CRPCHeader Header;
        internal PayableComponent Payable;
        internal IntPtr Owner, PayablePointer;
        internal float GroundY;
        internal Il2CppSystem.Action<Player> PayCallback, StartCallback;
        internal Player Payer;
        internal FarmSpecialistKind Target;

        internal PaymentPoint(Slot slot, bool rebuy) : this(slot.FarmKey, slot.Site, rebuy) => Slot = slot;
        internal PaymentPoint(int farmKey, FarmPastureSite site, bool rebuy) => (FarmKey, Site, Rebuy) = (farmKey, site, rebuy);
        internal bool ClientMirror => Slot == null;
#if BIE || (ANDROID && IL2CPP)
        internal FarmPastureSync.BuyKind BuyKind => Rebuy ? FarmPastureSync.BuyKind.Rebuy : FarmPastureSync.BuyKind.Build;
#endif
        internal int Price => Rebuy ? FarmPasturePolicy.RebuyPrice : FarmPasturePolicy.Price;
    }

    private static readonly Dictionary<int, Slot> Slots = new();
    private static readonly Dictionary<IntPtr, PaymentPoint> Owners = new();
    private static readonly Dictionary<IntPtr, PaymentPoint> Payables = new();
    private static readonly List<Slot> PenSlots = new();
    private static readonly List<Slot> SignSlots = new();
    private static readonly List<PaymentPoint> PendingPayments = new();
    private static readonly List<Slot> RetiredSigns = new List<Slot>();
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
    private static bool _installed, _rebound, _toolsPrebound;
    private static SpriteRenderer _reference;
    private static float? _townLeftX, _townRightX;
    private static readonly List<float> Threats = new();
    private static double _nextThreatScan;
    private static float _animationTime;
    private static Slot _selectedOne, _selectedTwo;
    private static bool _signsBlocked;
    private static double _nextSignTick;
    private static bool _warned;

    internal static void Tick()
    {
        try
        {
#if BIE || (ANDROID && IL2CPP)
            if (FarmPastureNetwork.IsOnlineClient)
            {
                if (!ReferenceEquals(_world, null) || Slots.Count != 0) ClearHost("online-client");
                FarmPastureNetwork.Tick();
                TickClient();
                return;
            }
            ClearClient("host-mode");
#endif
            TickWorld();
        }
        catch (Exception e) { Warn("tick", e); }
#if BIE || (ANDROID && IL2CPP)
        if (!FarmPastureNetwork.IsOnlineClient)
        {
            try { FarmPastureNetwork.Tick(); }
            catch (Exception e) { Warn("network tick", e); }
        }
#endif
    }

    private static bool FeatureEnabled => ModConfig.Enabled?.Value == true && ModConfig.FarmPastureEnabled?.Value == true;
    private static bool HostEnabled => FeatureEnabled && FarmPasturePersistence.HasWorldAuthSafe();

    private static bool WorldRunning(Game game)
    {
        if (game == null || Time.timeScale <= 0f) return false;
        return game.state == Game.State.Playing
#if BIE || (ANDROID && IL2CPP)
            || FarmPastureNetwork.RemoteMenuOpen(game)
#endif
            ;
    }

    internal static bool HostPaymentsPaused => !WorldRunning(_game) || IslandSaveData.isSavingGame || !_game.CanSave;

    private static void NotifyHostDirty()
    {
#if BIE || (ANDROID && IL2CPP)
        FarmPastureNetwork.NotifyHostDirty();
#endif
    }

    internal static bool ShouldBlockNewFarmland(float centerX)
    {
        try
        {
            if (!HostEnabled) return false;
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

    private static void EnsureInstalled()
    {
        if (_installed) return;
        FarmSpecialistCitizen.SetToolSprite(KeeperKind, FarmPastureVisuals.ToolSprite(KeeperKind));
        FarmSpecialistCitizen.SetToolSprite(GroomKind, FarmPastureVisuals.ToolSprite(GroomKind));
        FarmSpecialistCitizen.RegisterCallbacks(KeeperKind, (farmer, _) => OnPromoted(farmer, KeeperKind),
            OnReleased, null, () => CanRecruit(KeeperKind));
        FarmSpecialistCitizen.RegisterCallbacks(GroomKind, (farmer, _) => OnPromoted(farmer, GroomKind),
            OnReleased, null, () => CanRecruit(GroomKind));
        _installed = true;
    }

    private static void TickWorld()
    {
        if (!HostEnabled)
        {
            if (!ReferenceEquals(_world, null) || Slots.Count != 0 || _installed) ClearHost("disabled");
            return;
        }
        EnsureInstalled();

        var managers = Managers.Inst;
        var game = managers?.game;
        var world = managers?.world;
        var kingdom = managers?.kingdom;
        var layer = world != null ? world.gameLayer : null;
        var global = GlobalSaveData._loaded;
        Game.State state = game != null ? game.state : default;
        if (state is Game.State.SailingAway or Game.State.Loss or Game.State.GreedDefeat
            && SameIsland(game, world, layer, global))
        {
            BlockPayments();
            return;
        }

        bool suspended = state is Game.State.Menu or Game.State.Loading
            or Game.State.WaitingForP2 or Game.State.SelectingP2Appearance;
        if (game == null || world == null || kingdom == null || layer == null || global == null
            || (state != Game.State.Playing && !suspended)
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
            EnsureInstalled();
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
            _reference = ZhugeVisuals.FindReferenceRenderer(layer);
        }

        double now = AndroidUnityCompat.UnscaledSeconds();
        bool worldRunning = WorldRunning(game);
        bool saving = IslandSaveData.isSavingGame;
        if (state == Game.State.Loading && !saving && !IslandSaveData.poppingObjectsToScene
            && !Level.isGenerating && !_toolsPrebound && CampaignSaveData.current != null)
            RestoreSavedToolsEarly();
        if (worldRunning && !saving && now >= _nextScan)
        {
            _nextScan = now + 1d;
            Scan();
        }
        if (Slots.Count == 0) return;

        if (RetiredSigns.Count > 0)
        {
            for (int i = RetiredSigns.Count - 1; i >= 0; i--)
            {
                Slot slot = RetiredSigns[i];
                RetiredSigns.RemoveAt(i);
                if (slot.Build != null) RemoveSign(slot);
            }
        }
        if (saving || state != Game.State.Playing || !worldRunning) CancelPendingTransactions();
        for (int i = PendingPayments.Count - 1; i >= 0; i--)
            ReleaseFinishedPayment(PendingPayments[i]);

        float dt = worldRunning && !saving ? Math.Min(Time.deltaTime, 0.1f) : 0f;
        if (dt > 0f && PenSlots.Count > 0) TickPens(managers, dt, now);
        if (PenSlots.Count > 0) RefreshRebuyPayments(worldRunning && !saving);

        if (SignSlots.Count == 0) return;

        bool blocked = HostPaymentsPaused;
        if (blocked != _signsBlocked)
        {
            _signsBlocked = blocked;
            _nextSignTick = 0d;
            foreach (Slot slot in SignSlots)
                SetPaymentBlocked(slot.Build, blocked);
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
                slot.SignLight?.Tick(worldRunning && !saving);
            }
        }
    }

    private static bool SameIsland(Game game, World world, Transform layer, GlobalSaveData global)
        => game != null && game == _game && world == _world && layer != null && layer == _layer
            && global != null && global.Pointer == _global?.Pointer && global.currentCampaign == _campaignSlot
            && global.currentChallenge == _challenge && game.currentLand == _land && _campaign != null
            && CampaignSaveData.current?.Pointer == _campaign.Pointer;

    private static bool _hostNight;

    private static bool Daylight(Managers managers)
    {
        var director = managers?.director;
        bool daylight = false;
        if (director != null && managers.enemies != null)
        {
#if KTC_GAME_248 || KTC_GAME_250 || MONO
            float dayEnd = director.DayEnd;
#else
            float dayEnd = director.dayEnd;
#endif
            daylight = FarmPasturePolicy.CanWorkAtPasture(director.IsDaytime && !director.IsNight,
                managers.enemies.isRedMoon, director.currentTime, dayEnd, hasThreat: false);
        }

        return daylight;
    }

    private static void TickPens(Managers managers, float dt, double now)
    {
        _animationTime = (_animationTime + dt) % 60f;
        if (now >= _nextThreatScan)
        {
            _nextThreatScan = now + 0.18d;
            ZhugeLiumaRuntime.ReadThreats(_layer, Threats);
        }

        bool daylight = Daylight(managers);
        _hostNight = !daylight;
        foreach (Slot slot in PenSlots)
        {
            if (slot.PenRoot == null || slot.View == null || !Eligible(slot.Farm)) continue;
            float farmX = slot.Farm.transform.position.x;
            bool inside = _townLeftX is float left && _townRightX is float right && left < farmX && farmX < right;
            float shelter = ZhugeMuNiuPolicy.HomeShelterCenter(slot.Farm.level, farmX, _kingdom.campfirePosition, inside);
            bool keeperWorking = TickKeeper(slot, daylight, shelter, dt);
            int coins = slot.Cycle.Tick(dt, keeperWorking);
            if (coins > 0) DropCoins(slot, coins);
            TickGroom(slot, daylight, shelter, keeperWorking, dt);
            slot.View.Draw(slot.Cycle, !daylight, dt);
            slot.PenLight?.Tick(true);
        }
    }

    private static bool TickKeeper(Slot slot, bool daylight, float shelter, float dt)
    {
        var farmer = slot.Keeper;
        if (!IsLive(farmer, KeeperKind))
        {
            ReleaseInvalidCitizen(slot, KeeperKind, farmer);
            return false;
        }

        var position = farmer.transform.position;
        float x = position.x;
        bool work = daylight && !FarmPasturePolicy.ThreatNearby(x, slot.Site, Threats);
        bool knocked = FarmSpecialistCitizen.IsKnockedBack(farmer);
        float home = shelter - FarmPasturePolicy.ShelterOffset;
        bool facing = slot.Site.Side > 0;
        int frame = 0;
        float speed = 1.8f;
        float target = work
            ? slot.Site.Center + slot.Site.Side * FarmPasturePolicy.KeeperWorkOffset(slot.Cycle.Phase, slot.Cycle.Progress)
            : home;

        if (work || knocked) slot.KeeperLeisureCenter = null;
        else if (slot.KeeperLeisureCenter == shelter || x == home)
        {
            if (slot.KeeperLeisureCenter != shelter)
            {
                slot.KeeperLeisureCenter = shelter;
                slot.KeeperLeisure = default;
            }
            (target, speed, facing, frame) = slot.KeeperLeisure.Advance(dt, shelter);
        }

        float next = Mathf.MoveTowards(x, target, speed * dt);
        if (next != x) facing = next > x;
        bool atWork = work && !knocked && (slot.KeeperAtWork || next == target);
        if (atWork)
        {
            frame = FarmPasturePolicy.KeeperWorkFrame(slot.Cycle.Phase, slot.Cycle.Progress);
            if (slot.Cycle.Phase == FarmPasturePhase.Idle && next != x)
                frame = FarmPasturePolicy.KeeperWalkFrame(_animationTime);
        }
        else if (!knocked && next != x && slot.KeeperLeisureCenter == null)
            frame = FarmPasturePolicy.KeeperWalkFrame(_animationTime);

        position.z = FarmPastureDepthContract.ResolveKeeperDepth(_layer.position.z);
        FarmSpecialistCitizen.UpdateCitizenPose(farmer, FarmPastureVisuals.KeeperFrame(frame), facing, next, position, dt);
        StoreKeeperPose(slot, frame, facing, farmer.transform.position);
        slot.KeeperAtWork = atWork && !FarmSpecialistCitizen.IsKnockedBack(farmer);
        return slot.KeeperAtWork;
    }

    private static void StoreKeeperPose(Slot slot, int frame, bool facing, Vector3 position)
    {
        (slot.LastKeeperFrame, slot.LastKeeperFacingRight) = ((byte)frame, facing);
        (slot.LastKeeperX, slot.LastKeeperY) = (position.x, position.y);
        slot.HasKeeperPose = true;
    }

    private static void TickGroom(Slot slot, bool daylight, float shelter, bool keeperWorking, float dt)
    {
        var farmer = slot.Groom;
        if (!IsLive(farmer, GroomKind))
        {
            ReleaseInvalidCitizen(slot, GroomKind, farmer);
            float unused = slot.Site.Center;
            slot.View.AdvanceHay(FarmPasturePhase.Idle, 0f, true, dt, ref unused);
            return;
        }

        float x = farmer.transform.position.x;
        bool work = daylight && !FarmPasturePolicy.ThreatNearby(x, slot.Site, Threats);
        bool knocked = FarmSpecialistCitizen.IsKnockedBack(farmer);
        float home = shelter + FarmPasturePolicy.ShelterOffset;
        float target = work ? slot.Site.Center + slot.Site.Side * 1.15f : home;
        float speed = 1.45f;
        bool facing = slot.Site.Side < 0;
        if (work || knocked) slot.GroomLeisureCenter = null;
        else if (slot.GroomLeisureCenter == shelter || x == home)
        {
            if (slot.GroomLeisureCenter != shelter)
            {
                slot.GroomLeisureCenter = shelter;
                slot.GroomLeisure = default;
            }
            (target, speed, facing) = slot.GroomLeisure.Advance(dt, shelter);
        }

        float next = Mathf.MoveTowards(x, target, speed * dt);
        bool atWork = work && !knocked && (slot.GroomAtWork || next == target);
        if (atWork) next = x;
        else if (next != x) facing = next > x;
        var (phase, idle) = FarmPasturePolicy.GroomSchedule(slot.Cycle, keeperWorking);
        var hay = slot.View.AdvanceHay(phase, idle, !atWork, dt, ref next);
        if (atWork)
        {
            if (hay.Active)
            {
                speed = hay.Pace;
                facing = hay.Facing > 0f;
            }
            else
            {
                next = Mathf.MoveTowards(x, target, speed * dt);
                if (next != x) facing = next > x;
            }
        }

        bool moved = FarmSpecialistCitizen.SyncCitizenPosition(farmer, facing, next, dt);
        slot.GroomAtWork = atWork && moved;
        if (!moved || next == x) speed = 0f;
        var position = farmer.transform.position;
        if (slot.GroomAtWork && hay.TriggerAttack) slot.GroomAttackCounter = (byte)((slot.GroomAttackCounter + 1) & 15);
        (slot.LastGroomX, slot.LastGroomY) = (position.x, position.y);
        (slot.LastGroomFacingRight, slot.LastGroomAtWork, slot.LastGroomMoving) = (facing, slot.GroomAtWork, speed > 0f);
        slot.LastGroomReadyAttack = slot.GroomAtWork && hay.ReadyAttack;
        slot.LastGroomCarrying = slot.GroomAtWork && hay.Carrying;
        slot.HasGroomPose = true;
        slot.View.DrawGroom(position, speed, facing, slot.GroomAtWork, hay);
    }

    private static Farmer Citizen(Slot slot, FarmSpecialistKind kind) => kind == KeeperKind ? slot.Keeper : slot.Groom;

    private static bool IsLive(Farmer farmer, FarmSpecialistKind kind)
        => farmer != null && farmer.isActiveAndEnabled && _layer != null && farmer.transform.IsChildOf(_layer)
            && FarmSpecialistCitizen.TryGetKind(farmer, out var actual) && actual == kind;

    private static void SetCitizen(Slot slot, FarmSpecialistKind kind, Farmer farmer)
    {
        if (kind == KeeperKind)
        {
            slot.Keeper = farmer;
            slot.HasKeeperPose = false;
            slot.KeeperAtWork = false;
            slot.KeeperLeisureCenter = null;
        }
        else
        {
            slot.Groom = farmer;
            slot.HasGroomPose = false;
            slot.GroomAtWork = false;
            slot.GroomLeisureCenter = null;
            if (farmer == null) slot.View?.RemoveGroom();
        }
    }

    private static void ReleaseInvalidCitizen(Slot slot, FarmSpecialistKind kind, Farmer farmer)
    {
        if (ReferenceEquals(farmer, null)) return;
        FarmSpecialistCitizen.UnbindCitizen(farmer, restoreNative: true);
        SetCitizen(slot, kind, null);
    }

    private static bool HasLivePen(Slot slot)
        => slot.PenRoot != null && slot.PenRoot.activeInHierarchy && Eligible(slot.Farm);

    private static int CountMissing(FarmSpecialistKind kind)
    {
        int count = 0;
        foreach (Slot slot in PenSlots)
            if (HasLivePen(slot) && !IsLive(Citizen(slot, kind), kind)) count++;
        return count;
    }

    private static bool RecruitmentOpen()
    {
        if (!_rebound || _campaignKey == null || !HostEnabled || _layer == null) return false;
        var managers = Managers.Inst;
        var game = managers?.game;
        if (!WorldRunning(game) || IslandSaveData.isSavingGame) return false;
        return SameIsland(game, managers?.world, managers?.world?.gameLayer, GlobalSaveData._loaded);
    }

    private static bool CanRecruit(FarmSpecialistKind kind) => RecruitmentOpen() && CountMissing(kind) > 0;

    private static void OnPromoted(Farmer farmer, FarmSpecialistKind kind)
    {
        Slot nearest = null;
        float distance = float.PositiveInfinity;
        if (RecruitmentOpen() && farmer.transform.IsChildOf(_layer))
        {
            float x = farmer.transform.position.x;
            foreach (Slot slot in PenSlots)
            {
                if (!HasLivePen(slot) || IsLive(Citizen(slot, kind), kind)) continue;
                float d = MathF.Abs(x - slot.Site.Center);
                if (d >= distance) continue;
                (nearest, distance) = (slot, d);
            }
        }
        if (nearest == null || !BindCitizen(nearest, farmer, kind))
            FarmSpecialistCitizen.UnbindCitizen(farmer, restoreNative: true);
        else _kingdom.ReassignFarms();
    }

    private static bool BindCitizen(Slot slot, Farmer farmer, FarmSpecialistKind kind)
    {
        if (FarmSpecialistCitizen.IsSpecialist(farmer)) return false;
        ReleaseInvalidCitizen(slot, kind, Citizen(slot, kind));
        if (kind == GroomKind && !slot.View.CreateGroom(farmer.transform.position)) return false;
        if (!FarmSpecialistCitizen.BindCitizen(farmer, kind, _layer, _reference, orderOffset: 0, attachVisual: kind == KeeperKind))
        {
            if (kind == GroomKind) slot.View.RemoveGroom();
            return false;
        }
        SetCitizen(slot, kind, farmer);
        if (kind == KeeperKind)
        {
            var position = farmer.transform.position;
            position.z = FarmPastureDepthContract.ResolveKeeperDepth(_layer.position.z);
            bool facing = farmer.transform.localScale.x > 0f;
            FarmSpecialistCitizen.UpdateCitizenPose(farmer, FarmPastureVisuals.KeeperFrame(0), facing, position.x, position, 0f);
            StoreKeeperPose(slot, 0, facing, position);
        }
        return true;
    }

    private static void OnReleased(Farmer farmer)
    {
        foreach (Slot slot in PenSlots)
        {
            if (slot.Keeper == farmer) { SetCitizen(slot, KeeperKind, null); return; }
            if (slot.Groom == farmer) { SetCitizen(slot, GroomKind, null); return; }
        }
    }

    private static FarmSpecialistKind RebuyKind(Slot slot)
        => FarmPasturePolicy.RebuyKind(slot.Record?.InitialToolsIssued == true, _rebound,
            !IsLive(slot.Keeper, KeeperKind), !IsLive(slot.Groom, GroomKind),
            CountMissing(KeeperKind), FarmSpecialistCitizen.CountTools(KeeperKind, _layer),
            CountMissing(GroomKind), FarmSpecialistCitizen.CountTools(GroomKind, _layer));

    private static void RefreshRebuyPayments(bool playing)
    {
        bool open = playing && PaymentsOpen(remote: NetworkBigBoss.IsOnline)
            && (NetworkBigBoss.IsOnline || IsLocal(_kingdom.playerOne) || IsLocal(_kingdom.playerTwo));
        int missingKeepers = open ? CountMissing(KeeperKind) : 0;
        int missingGrooms = open ? CountMissing(GroomKind) : 0;
        int keeperTools = open ? FarmSpecialistCitizen.CountTools(KeeperKind, _layer) : 0;
        int groomTools = open ? FarmSpecialistCitizen.CountTools(GroomKind, _layer) : 0;
        foreach (Slot slot in PenSlots)
        {
            var point = slot.Rebuy;
            if (point?.Payable == null) continue;
            var target = FarmPasturePolicy.RebuyKind(slot.Record?.InitialToolsIssued == true, _rebound,
                !IsLive(slot.Keeper, KeeperKind), !IsLive(slot.Groom, GroomKind),
                missingKeepers, keeperTools, missingGrooms, groomTools);
            bool blocked = !open || !HasLivePen(slot) || target == FarmSpecialistKind.None;
            bool wasBlocked = point.Payable.forceBlockPayment;
            SetPaymentBlocked(point, blocked);
            if ((blocked && !wasBlocked) || (point.Payment.Payer != 0 && (blocked || point.Target != target)))
                CancelPending(point);
        }
    }

    private static DroppableTool SpawnTool(Slot slot, FarmSpecialistKind kind, bool atSign)
    {
        var position = slot.PenRoot.transform.position;
        position.x = atSign ? slot.Site.SignX : slot.Site.Center + (kind == KeeperKind ? -0.8f : 0.8f) * slot.Site.Side;
        position.y = ResolveGroundY(position.x, slot.Farm.transform.position.y) + 0.25f;
        position.z = FarmPastureDepthContract.ResolveToolDropDepth(_layer.position.z);
        return FarmSpecialistCitizen.SpawnTool(_layer, slot.PenRoot, kind, position, Vector2.zero,
            FarmPastureVisuals.ToolSprite(kind));
    }

    private static bool IssueInitialTools(Slot slot)
    {
        var record = slot.Record;
        if (!_rebound || record == null || record.InitialToolsIssued) return false;
        DroppableTool keeper = null;
        bool issued = false;
        try
        {
            if (FarmPasturePolicy.NeedsInitialTool(record.InitialToolsIssued, _rebound, IsLive(slot.Keeper, KeeperKind))
                && (keeper = SpawnTool(slot, KeeperKind, atSign: false)) == null) return false;
            if (FarmPasturePolicy.NeedsInitialTool(record.InitialToolsIssued, _rebound, IsLive(slot.Groom, GroomKind))
                && SpawnTool(slot, GroomKind, atSign: false) == null) return false;
            record.InitialToolsIssued = issued = true;
            return true;
        }
        finally
        {
            if (!issued && keeper != null) Pool.Despawn(keeper.gameObject);
        }
    }

    private static void RestoreIslandSnapshot()
    {
        var targets = new List<(Slot Slot, FarmSpecialistKind Kind)>();
        var savedXs = new List<float>();
        foreach (Slot slot in PenSlots)
        {
            if (slot.Record.KeeperActorX is float keeperX)
            {
                targets.Add((slot, KeeperKind));
                savedXs.Add(keeperX);
            }
            if (slot.Record.GroomActorX is float groomX)
            {
                targets.Add((slot, GroomKind));
                savedXs.Add(groomX);
            }
        }

        var matches = new List<(int SavedIndex, int LiveIndex)>();
        if (savedXs.Count > 0)
        {
            var farmers = new List<Farmer>();
            var liveXs = new List<float>();
#if MONO
            var nativeFarmers = _kingdom.Farmers;
#else
            var nativeFarmers = _kingdom._farmers;
#endif
            if (nativeFarmers != null)
                foreach (var farmer in nativeFarmers)
                {
                    if (farmer == null || !farmer.isActiveAndEnabled || !farmer.transform.IsChildOf(_layer)
                        || FarmSpecialistCitizen.IsSpecialist(farmer)
                        || FarmSpecialistCitizen.IsTemporaryOrPlayerControlled(farmer)
                        || !FarmSpecialistCitizen.TryGetPopSpawnX(farmer, out float popX)) continue;
                    farmers.Add(farmer);
                    liveXs.Add(popX);
                }
            FarmSpecialistCitizen.MatchNearestIndices(savedXs, liveXs, FarmPasturePolicy.ActorMatchDistance, matches);
            bool bound = false;
            foreach (var (saved, live) in matches)
                bound |= BindCitizen(targets[saved].Slot, farmers[live], targets[saved].Kind);
            if (bound) _kingdom.ReassignFarms();
        }

        if (!_toolsPrebound)
        {
            RestoreSavedTools(PenSlots, matches, recordSelector: static slot => slot.Record);
            _toolsPrebound = true;
        }
    }

    private static void RestoreSavedToolsEarly()
    {
        string key = FarmPasturePersistence.CurrentCampaignKey(_global, CampaignSaveData.current);
        if (key == null || _land < 0) return;
        _toolsPrebound = true;
        var records = FarmPasturePersistence.Enumerate(key, _land);
        if (records.Count == 0) return;
        RestoreSavedTools(records, new List<(int SavedIndex, int LiveIndex)>(), recordSelector: static r => r);
    }

    private static void RestoreSavedTools<T>(IReadOnlyList<T> items, List<(int SavedIndex, int LiveIndex)> matches,
        Func<T, FarmPastureRecord> recordSelector)
    {
        var savedXs = new List<float>();
        var kinds = new List<FarmSpecialistKind>();
        for (int i = 0; i < items.Count; i++)
        {
            var record = recordSelector(items[i]);
            if (record == null) continue;
            AddTools(record.KeeperToolXs, KeeperKind);
            AddTools(record.GroomToolXs, GroomKind);
        }
        if (savedXs.Count == 0) return;
        var liveXs = new List<float>();
        var tools = new List<DroppableTool>();
        foreach (var tool in _layer.GetComponentsInChildren<DroppableTool>(false))
        {
            if (tool == null || !tool.isActiveAndEnabled || tool.pickedUp || tool.parentShopRef != null
                || FarmSpecialistCitizen.IsSpecialistTool(tool) || !tool.CompareTag("Scythe")) continue;
            tools.Add(tool);
            liveXs.Add(tool.transform.position.x);
        }
        FarmSpecialistCitizen.MatchNearestIndices(savedXs, liveXs, ToolMatchDistance, matches);
        foreach (var (saved, live) in matches)
            FarmSpecialistCitizen.TrackExistingTool(tools[live], kinds[saved], FarmPastureVisuals.ToolSprite(kinds[saved]));

        void AddTools(List<float> xs, FarmSpecialistKind kind)
        {
            if (xs == null) return;
            foreach (float x in xs)
            {
                savedXs.Add(x);
                kinds.Add(kind);
            }
        }
    }

    internal static void PrepareBeforeIslandSave(int campaign, int land, int challenge)
    {
        var managers = Managers.Inst;
        if (!SameIsland(managers?.game, managers?.world, managers?.world?.gameLayer, GlobalSaveData._loaded)
            || challenge != _challenge || (land == -1 ? _campaign.CurrentLand : land) != _land
            || (challenge == 0 && Math.Max(0, campaign) != Math.Max(0, _campaignSlot))) return;
        WriteIslandSnapshot();
    }

    private static void SaveAndRequestNativeSave()
    {
        WriteIslandSnapshot();
        _game.TriggerSave();
    }

    private static void WriteIslandSnapshot()
    {
        if (!_rebound || PenSlots.Count == 0) return;
        foreach (Slot slot in PenSlots)
        {
            var record = slot.Record;
            record.KeeperActorX = IsLive(slot.Keeper, KeeperKind) ? slot.Keeper.transform.position.x : null;
            record.GroomActorX = IsLive(slot.Groom, GroomKind) ? slot.Groom.transform.position.x : null;

            record.KeeperToolXs?.Clear();
            record.GroomToolXs?.Clear();
            record.SanitizeActorAndToolPositions();
        }

        var xs = new List<float>();
        CollectTools(KeeperKind);
        CollectTools(GroomKind);
        FarmPasturePersistence.WriteSnapshot();

        void CollectTools(FarmSpecialistKind kind)
        {
            FarmSpecialistCitizen.CollectToolXs(kind, _layer, xs);
            foreach (float x in xs)
            {
                if (!float.IsFinite(x)) continue;
                Slot nearest = PenSlots[0];
                foreach (Slot slot in PenSlots)
                    if (MathF.Abs(x - slot.Site.Center) < MathF.Abs(x - nearest.Site.Center)) nearest = slot;
                if (kind == KeeperKind) (nearest.Record.KeeperToolXs ??= new List<float>()).Add(x);
                else (nearest.Record.GroomToolXs ??= new List<float>()).Add(x);
            }
        }
    }

    private static void ClearSpecialists(bool clearPopSpawnXs = true)
    {
        FarmSpecialistCitizen.Clear(true, kind: KeeperKind, resumeBehaviour: false, clearPopSpawnXs: clearPopSpawnXs);
        FarmSpecialistCitizen.Clear(true, kind: GroomKind, resumeBehaviour: false, clearPopSpawnXs: false);
        _installed = _rebound = _toolsPrebound = false;
        _nextThreatScan = _animationTime = 0f;
        _townLeftX = _townRightX = null;
        Threats.Clear();
    }

    private static Slot SelectedSlot(Player player)
    {
        var payable = player?.selectedPayable;
        return payable != null && Payables.TryGetValue(payable.Pointer, out var point) && !point.Rebuy ? point.Slot : null;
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
        => Eligible(farm) && _world != null
            && FarmPasturePolicy.CanOfferSign(_world.IsWinter, farm.CanSpawnNewFarmland(), ZhugeMuNiuRuntime.HasMuNiuOnFarm(farm));

    private static void Scan()
    {
        CampaignSaveData campaign = CampaignSaveData.current;
        if (_campaign?.Pointer != campaign?.Pointer && _campaign != null)
        {
            ClearSlots();
            ClearSpecialists();
            EnsureInstalled();
        }
        _campaign = campaign;
        _campaignKey = FarmPasturePersistence.CurrentCampaignKey(_global, _campaign);
        if (_campaignKey == null || _land < 0 || _notFarmable < 0) return;

        _townLeftX = ZhugeRuntime.FindTownWallX(_kingdom, _layer, Side.Left);
        _townRightX = ZhugeRuntime.FindTownWallX(_kingdom, _layer, Side.Right);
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
            if (Slots.TryGetValue(key, out Slot existing) && existing.PenRoot != null)
            {
                EnsureRebuyPoint(existing);
                continue;
            }
            if (existing != null) RemoveSign(existing);
            if (OverlapsExistingFarmland(record.Site)) continue;
            var slot = existing ?? new Slot { Farm = farm, FarmKey = key };
            slot.Seen = true;
            slot.Site = record.Site;
            slot.Record = record;
            if (PreparePen(slot))
            {
                Slots[key] = slot;
                ActivatePen(slot);
            }
        }

        if (!_rebound)
        {
            RestoreIslandSnapshot();
            _rebound = true;
            FarmSpecialistCitizen.ClearPopSpawnXs();
        }
        if (_game.CanSave)
        {
            bool issued = false;
            foreach (Slot slot in PenSlots) issued |= IssueInitialTools(slot);
            if (issued) SaveAndRequestNativeSave();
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
                if (HeaderMatches(existing.Build)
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
        float borderX = _kingdom.GetBorderSideIntact(direction);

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

    private static GameObject NewRoot(string name, float x, float y, Transform layer)
    {
        var root = new GameObject(name);
        root.SetActive(false);
        root.transform.SetParent(layer, false);
        root.transform.position = new Vector3(x, y, layer.position.z);
        return root;
    }

    private static bool CreateSign(Slot slot)
    {
        try
        {
            FarmPastureVisuals.Prepare(slot.Farm);
            slot.Build = new PaymentPoint(slot, rebuy: false);
            CreatePaymentPoint(slot.Build);
            var root = slot.Build.Root;
            slot.Sign = FarmPastureVisuals.CreateSign(root.transform, slot.Site.SignX, root.transform.position.y,
                _layer.position.z, false);
            slot.SignLight = new CustomShopLighting("FarmPastureSign");
            slot.SignLight.Attach(root.transform, BiomeHolder.Inst?.BiomeIndex ?? -1);
            root.SetActive(true);
            SignSlots.Add(slot);
            slot.Build.Payable.forceBlockPayment = HostPaymentsPaused;
            NotifyHostDirty();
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

    private static void CreatePaymentPoint(PaymentPoint point, bool mirror = false, float? groundYOverride = null)
    {
#if IL2CPP
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(FarmPasturePayOwner)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(FarmPasturePayOwner),
                new RegisterTypeOptions { Interfaces = new[] { typeof(IPayableComponentOwner) } });
#endif
        var layer = _layer;
#if BIE || (ANDROID && IL2CPP)
        if (mirror) layer = _clientLayer;
#endif
        float groundY = point.GroundY = groundYOverride ?? ResolveGroundY(point.Site.SignX, point.Slot.Farm.transform.position.y);
        point.Root = NewRoot(point.Rebuy ? "KEM_FarmPastureRebuy" : "KEM_FarmPastureSign", point.Site.SignX, groundY, layer);
        if (!mirror) point.Root.AddComponent<CRPCStamp>();
        var payOwner = point.Root.AddComponent<FarmPasturePayOwner>();
        point.Owner = payOwner.Pointer;
#if BIE || (ANDROID && IL2CPP)
        if (mirror) point.PayCallback = (Il2CppSystem.Action<Player>)((Player _) => BeginClientPurchase(point.Payable));
        else
#endif
            point.PayCallback = (Il2CppSystem.Action<Player>)((Player player) => Complete(point, player));
        Owners.Add(point.Owner, point);

        var payable = point.Payable = point.Root.AddComponent<PayableComponent>();
        payable.forceBlockPayment = true;
        var owner = payOwner.Cast<IPayableComponentOwner>();
        payable.Init(owner);
        payable.Price = point.Price;
        payable.Currency = CurrencyType.Coins;
        payable.priceIncrease = 0;
        payable.indicatorSpacing = 0.4f;
        payable.indicatorOffset = Vector2.zero;
        payable.playerPayPointOffset = Vector2.zero;
        payable.playerPayDistance = 1.15f;
        payable.payablePlacementExclusionDistance = 0f;
        payable.payablePlacementExclusionOffset = Vector2.zero;
        payable.repositionInSplitScreen = false;
        payable.glowOnSelect = false;
        payable.needsNewNetId = false;
        if (!mirror)
        {
            point.StartCallback = (Il2CppSystem.Action<Player>)((Player player) => Start(point, player));
#if MONO
            payable.OnTransactionStartedCallback += point.StartCallback;
#else
            payable.add_OnTransactionStartedCallback(point.StartCallback);
#endif
        }
        if (owner.OnPay == null || owner.CanPay(null) || owner.IsLocked(null, out var reason)
            || reason != LockIndicator.LockReason.NotLocked)
            throw new InvalidOperationException("Pasture payment owner interface mismatch");

        point.PayablePointer = payable.Pointer;
        Payables.Add(point.PayablePointer, point);
        if (mirror) return;
        point.Postbox = NetworkPostbox.Instance;
        if (point.Postbox == null) throw new InvalidOperationException("Pasture payment postbox unavailable");
        point.Header = point.Postbox.RegisterObject(point.Root, CRPCType.SemiStatic);
        if (!HeaderMatches(point)) throw new InvalidOperationException("Pasture payment header mismatch");
    }

    private static uint PenSeed(int farmKey, int land) => unchecked((uint)farmKey * 2654435761u + (uint)land * 16777619u);

    private static bool PreparePen(Slot slot)
    {
        try
        {
            FarmPastureVisuals.Prepare(slot.Farm);
            float groundY = ResolveGroundY(slot.Site.Center, slot.Farm.transform.position.y);
            slot.PenRoot = NewRoot("KEM_FarmPasture", slot.Site.Center, groundY, _layer);
            slot.PenRoot.layer = _notFarmable;
            var protection = slot.PenRoot.AddComponent<BoxCollider2D>();
            protection.isTrigger = true;
            protection.size = new Vector2(FarmPasturePolicy.Width, 3f);
            protection.offset = new Vector2(0f, 0.5f);
            uint seed = PenSeed(slot.FarmKey, _land);
            slot.Cycle = new FarmPastureCycle(seed);
            slot.View = new FarmPastureVisuals.View(slot.PenRoot.transform, slot.Site, groundY, _layer.position.z, seed);
            slot.PenLight = new CustomShopLighting("FarmPasture");
            slot.PenLight.Attach(slot.PenRoot.transform, BiomeHolder.Inst?.BiomeIndex ?? -1);
            EnsureRebuyPoint(slot);
            return true;
        }
        catch (Exception e)
        {
            RemovePen(slot);
            Warn("prepare pasture", e);
            return false;
        }
    }

    private static void EnsureRebuyPoint(Slot slot)
    {
        if (HeaderMatches(slot.Rebuy) || NetworkPostbox.Instance == null) return;
        RemovePaymentPoint(slot.Rebuy);
        slot.Rebuy = new PaymentPoint(slot, rebuy: true);
        try
        {
            CreatePaymentPoint(slot.Rebuy);
            slot.Rebuy.Root.SetActive(true);
            NotifyHostDirty();
        }
        catch (Exception e)
        {
            RemovePaymentPoint(slot.Rebuy);
            slot.Rebuy = null;
            Warn("create pasture tool payable", e);
        }
    }

    private static bool HeaderMatches(PaymentPoint point)
    {
        if (point == null || point.Header == null || point.Postbox == null || point.Root == null || point.Payable == null
            || point.Postbox.Pointer != NetworkPostbox.Instance?.Pointer
            || point.Header.HeaderType != CRPCType.SemiStatic || point.Header.NetID == 0
            || point.Header.referencedGO != point.Root || point.Payable.parentHeaderRef?.Pointer != point.Header.Pointer
            || point.Header.RemoteMethodList == null || point.Header.RemoteMethodList.Count < 3) return false;
        return point.Postbox.MasterSemiCRPCHLookup.TryGetValue(point.Root, out var rootHeader)
            && rootHeader?.Pointer == point.Header.Pointer
            && point.Postbox.SemiStaticObjects.TryGetValue(point.Header.NetID, out var idHeader)
            && idHeader?.Pointer == point.Header.Pointer;
    }

    private static bool IsLocal(Player player)
        => player != null && player.hasLocalAuthority && _kingdom != null
            && (NetworkBigBoss.IsOnline ? player.playerId == 0 : player == _kingdom.playerOne || player == _kingdom.playerTwo);

    internal static Il2CppSystem.Action<Player> PayCallback(IntPtr owner)
        => Owners.TryGetValue(owner, out var point) ? point.PayCallback : null;

    internal static bool CanPay(IntPtr owner, Player player)
    {
        try
        {
            if (!Owners.TryGetValue(owner, out var point)) return false;
#if BIE || (ANDROID && IL2CPP)
            if (point.ClientMirror) return CanClientPay(point, player);
#endif
            if (!IsLocal(player) || point.Payment.Settled || !PaymentsOpen() || point.Root == null || !point.Root.activeInHierarchy
                || !Eligible(point.Slot.Farm)) return false;
            if (point.Rebuy)
            {
                var target = RebuyKind(point.Slot);
                if (target == FarmSpecialistKind.None
                    || (point.Payment.Payer != 0 && point.Target != target)) return false;
            }
            else if (!CanOfferSign(point.Slot.Farm))
            {
                RetireSignAfterCallback(point.Slot);
                CancelPending(point);
                return false;
            }

            long payer = player.Pointer.ToInt64();
            if (player._payState == Player.PayState.Completed)
                return player._completingPayable == point.Payable
                    && point.Payment.CanSettle(payer, true, Floating(player), point.Price);
            return point.Payment.Payer == 0 || point.Payment.Payer == payer;
        }
        catch (Exception e)
        {
            Warn("can pay", e);
            return false;
        }
    }

    private static bool PaymentsOpen(bool remote = false)
    {
        if (_campaignKey == null || !HostEnabled || HostPaymentsPaused || (!remote && _game.state != Game.State.Playing))
            return false;
        var managers = Managers.Inst;
        return SameIsland(managers?.game, managers?.world, managers?.world?.gameLayer, GlobalSaveData._loaded);
    }

    private static int Floating(Player player) => player._floatingCurrency?.Count ?? 0;
    private static bool Selected(Player player, PaymentPoint point)
        => player != null && point.Payable != null && player.selectedPayable == point.Payable;

    private static void Start(PaymentPoint point, Player player)
    {
        if (!CanPay(point.Owner, player) || !Selected(player, point) || !point.Payment.TryArm(player.Pointer.ToInt64())) return;
        point.Payer = player;
        if (point.Rebuy) point.Target = RebuyKind(point.Slot);
        PendingPayments.Add(point);
    }

    private static void Complete(PaymentPoint point, Player player)
    {
        if (point.Payment.Settled || player == null || player._completingPayable != point.Payable) return;
        Slot slot = point.Slot;
        bool charged = false;
        try
        {
            if (!CanPay(point.Owner, player) || !HeaderMatches(point))
            {
                Cancel(point, player);
                return;
            }

            if (point.Rebuy)
            {
                if (point.Target != RebuyKind(slot) || SpawnTool(slot, point.Target, atSign: true) == null)
                {
                    Cancel(point, player);
                    return;
                }
                charged = true;
                ReleasePayment(point);
                point.Payment.Reset();
                SetPaymentBlocked(point, true);
                _game.TriggerSave();
                return;
            }

            if (!SiteStillAvailable(slot) || !PreparePen(slot)
                || (slot.Record = FarmPasturePersistence.TryBuild(_global, _campaign, _campaignKey, _land,
                    slot.FarmKey, slot.Site)) == null)
            {
                RemovePen(slot);
                Cancel(point, player);
                return;
            }
            point.Payment.Settle();
            charged = true;
            ReleasePayment(point);
            RetireSignAfterCallback(slot);
            ActivatePen(slot);
            IssueInitialTools(slot);
            // Native Player consumes the floating coins before the queued save runs.
            SaveAndRequestNativeSave();
        }
        catch (Exception e)
        {
            if (!charged)
            {
                if (!point.Rebuy) RemovePen(slot);
                Cancel(point, player);
            }
            Warn("complete payment", e);
        }
    }

    private static void RetireSignAfterCallback(Slot slot)
    {
        SetPaymentBlocked(slot.Build, true);
        if (slot.Sign != null) slot.Sign.enabled = false;
        // The native player still holds the payable while evaluating or completing it.
        if (!RetiredSigns.Contains(slot)) RetiredSigns.Add(slot);
    }

    private static void ActivatePen(Slot slot)
    {
        slot.PenRoot.SetActive(true);
#if !ANDROID
        Physics2D.SyncTransforms();
#endif
        if (PenSlots.Count == 0) _hostNight = !Daylight(Managers.Inst);
        if (!PenSlots.Contains(slot)) PenSlots.Add(slot);
        NotifyHostDirty();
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
        for (int i = PendingPayments.Count - 1; i >= 0; i--)
            CancelPending(PendingPayments[i]);
    }

    private static void BlockPayments()
    {
        foreach (Slot slot in SignSlots) SetPaymentBlocked(slot.Build, true);
        foreach (Slot slot in PenSlots) SetPaymentBlocked(slot.Rebuy, true);
        _signsBlocked = true;
        CancelPendingTransactions();
    }

    private static void SetPaymentBlocked(PaymentPoint point, bool blocked)
    {
        if (point?.Payable == null || point.Payable.forceBlockPayment == blocked) return;
        point.Payable.forceBlockPayment = blocked;
        NotifyHostDirty();
    }

    private static void CancelPending(PaymentPoint point)
    {
        if (point?.Payable == null || point.Payment.Settled) return;
        try
        {
            Player payer = point.Payer;
            Cancel(point, payer);
            if (_kingdom != null)
            {
                if (_kingdom.playerOne != payer) Cancel(point, _kingdom.playerOne);
                if (_kingdom.playerTwo != payer) Cancel(point, _kingdom.playerTwo);
            }
        }
        catch (Exception e) { Warn("cancel payment", e); }
    }

    private static void ReleaseFinishedPayment(PaymentPoint point)
    {
        Player payer = point.Payer;
        if (payer == null || (payer._payState == Player.PayState.None && Floating(payer) == 0))
        {
            if (payer != null && payer._completingPayable == point.Payable) payer._completingPayable = null;
            ReleasePayment(point);
        }
    }

    private static void Cancel(PaymentPoint point, Player player)
    {
        if (player == null || !player.hasLocalAuthority || point.Payable == null) return;
        bool selected = Selected(player, point);
        Payable completing = player._completingPayable;
        if (!FarmPasturePolicy.OwnsUnsettledPayment(point.Payment.Settled, selected, completing == point.Payable, completing != null))
            return;
        player.CancelTransaction();
        player.DropFloatingCurrency();
        if (player._completingPayable == point.Payable) player._completingPayable = null;
        if (Selected(player, point)) player.DeselectPayable();
        if (point.Payer == player) ReleasePayment(point);
    }

    private static void ReleasePayment(PaymentPoint point)
    {
        point.Payer = null;
        point.Target = FarmSpecialistKind.None;
        point.Payment.Release();
        PendingPayments.Remove(point);
    }

    internal static void OnOwnerDisabled(IntPtr owner)
    {
        if (!Owners.TryGetValue(owner, out var point)) return;
        if (point.ClientMirror)
        {
            RemovePaymentPoint(point);
            point.Root = null;
            point.Payable = null;
            return;
        }
        if (point.Rebuy)
        {
            RemovePaymentPoint(point);
            point.Slot.Rebuy = null;
        }
        else RemoveSign(point.Slot);
    }

    private static void RemoveSign(Slot slot)
    {
        if (slot.Build == null) return;
        SignSlots.Remove(slot);
        RetiredSigns.Remove(slot);
        if (_selectedOne == slot) _selectedOne = null;
        if (_selectedTwo == slot) _selectedTwo = null;
        RemovePaymentPoint(slot.Build, slot.SignLight);
        slot.Build = null;
        slot.SignLight = null;
        slot.Sign = null;
        NotifyHostDirty();
    }

    private static void RemovePaymentPoint(PaymentPoint point, CustomShopLighting light = null)
    {
        if (point == null) return;
        Owners.Remove(point.Owner);
        try
        {
            if (point.Payable != null)
            {
                point.Payable.forceBlockPayment = true;
#if BIE || (ANDROID && IL2CPP)
                if (point.ClientMirror) DetachClientPayable(point.Payable);
                else
#endif
                    CancelPending(point);
                if (point.StartCallback != null)
                {
#if MONO
                    point.Payable.OnTransactionStartedCallback -= point.StartCallback;
#else
                    point.Payable.remove_OnTransactionStartedCallback(point.StartCallback);
#endif
                }
            }
        }
        catch (Exception e) { Warn("detach payable", e); }
        finally { Payables.Remove(point.PayablePointer); }
        try { Deregister(point); }
        catch (Exception e) { Warn("deregister payable", e); }
        DestroyRoot(point.Root, light);
        if (!point.ClientMirror)
        {
            ReleasePayment(point);
            NotifyHostDirty();
        }
    }

    private static void Deregister(PaymentPoint point)
    {
        if (point.Postbox == null || point.Root == null) return;
        var byRoot = point.Postbox.MasterSemiCRPCHLookup;
        var byId = point.Postbox.SemiStaticObjects;
        if (byRoot == null || byId == null) return;
        byRoot.TryGetValue(point.Root, out var registered);
        CRPCHeader header = point.Header;
        if (header == null && registered?.referencedGO == point.Root) header = registered;
        if (header == null || header.HeaderType != CRPCType.SemiStatic) return;
        bool ownsRoot = registered?.Pointer == header.Pointer;
        bool ownsId = byId.TryGetValue(header.NetID, out var indexed) && indexed?.Pointer == header.Pointer;
        if (ownsRoot && ownsId) point.Postbox.DeregisterObject(point.Root, header.NetID, CRPCType.SemiStatic);
        else
        {
            if (ownsRoot) byRoot.Remove(point.Root);
            if (ownsId) byId.Remove(header.NetID);
        }
    }

    private static void RemovePen(Slot slot)
    {
        FarmSpecialistCitizen.UnbindCitizen(slot.Keeper, restoreNative: true);
        FarmSpecialistCitizen.UnbindCitizen(slot.Groom, restoreNative: true);
        SetCitizen(slot, KeeperKind, null);
        SetCitizen(slot, GroomKind, null);
        PenSlots.Remove(slot);
        RemovePaymentPoint(slot.Rebuy);
        slot.Rebuy = null;
        DestroyRoot(slot.PenRoot, slot.PenLight);
        slot.PenRoot = null;
        slot.PenLight = null;
        slot.Cycle = null;
        slot.View = null;
        NotifyHostDirty();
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
        PenSlots.Clear();
        SignSlots.Clear();
        PendingPayments.Clear();
        RetiredSigns.Clear();
        Removed.Clear();

        _selectedOne = _selectedTwo = null;
        _signsBlocked = false;
        _nextSignTick = 0d;
    }

    internal static void Clear(string reason)
    {
#if BIE || (ANDROID && IL2CPP)
        ClearClient(reason);
#endif
        ClearHost(reason);
    }

    private static void ClearHost(string reason)
    {
        bool preservePopSpawnXs = reason == "world-changed" && ReferenceEquals(_world, null);
        ClearSlots();
        ClearSpecialists(clearPopSpawnXs: !preservePopSpawnXs);
        FarmPastureVisuals.Clear();
        if (reason == "driver-destroyed" || reason == "deinitialize" || reason == "destroy")
            FarmPasturePersistence.Clear();
        _farms = null;
        _farmCount = 0;
        _world = null;
        _kingdom = null;
        _layer = null;
        _reference = null;
        _game = null;
        _global = null;
        _campaign = null;
        _campaignKey = null;
        _land = _campaignSlot = _challenge = _siteMask = _notFarmable = 0;
        _nextScan = 0d;
        _hostNight = false;
#if BIE || (ANDROID && IL2CPP)
        HostSlotOrder.Clear();
#endif
        NotifyHostDirty();
    }

    internal static bool IsPasturePayable(Payable payable)
        => payable != null && Payables.ContainsKey(payable.Pointer);

#if BIE || (ANDROID && IL2CPP)
    private static readonly List<Slot> HostSlotOrder = new();

    internal static FarmPastureSync.Flags HostStatusFlags
    {
        get
        {
            var flags = FarmPastureSync.Flags.Active;
            if (HostPaymentsPaused) flags |= FarmPastureSync.Flags.Paused;
            if (PenSlots.Count == 0 ? !Daylight(Managers.Inst) : _hostNight) flags |= FarmPastureSync.Flags.Night;
            return flags;
        }
    }

    internal static FarmPastureSync.Snapshot CaptureHostStatus()
    {
        HostSlotOrder.Clear();
        var managers = Managers.Inst;
        if (!HostEnabled || _world == null || _campaignKey == null || _land is < 0 or > 64
            || !SameIsland(managers?.game, managers?.world, managers?.world?.gameLayer, GlobalSaveData._loaded))
            return FarmPastureSync.Snapshot.Empty;

        foreach (Slot slot in Slots.Values)
            if (slot.PenRoot != null || slot.Build?.Root != null) HostSlotOrder.Add(slot);
        HostSlotOrder.Sort(static (a, b) => a.FarmKey.CompareTo(b.FarmKey));
        if (HostSlotOrder.Count > FarmPastureSync.MaxSlots)
            HostSlotOrder.RemoveRange(FarmPastureSync.MaxSlots, HostSlotOrder.Count - FarmPastureSync.MaxSlots);

        var slots = new FarmPastureSync.SlotInfo[HostSlotOrder.Count];
        for (int i = 0; i < slots.Length; i++)
        {
            Slot slot = HostSlotOrder[i];
            bool built = slot.PenRoot != null;
            PaymentPoint point = built ? slot.Rebuy : slot.Build;
            var flags = slot.Site.Side > 0 ? FarmPastureSync.SlotFlags.SidePositive : 0;
            if (built) flags |= FarmPastureSync.SlotFlags.Built;
            if (point?.Payable != null && !point.Payable.forceBlockPayment)
                flags |= FarmPastureSync.SlotFlags.CanPay;
            float y = (built ? slot.PenRoot : slot.Build.Root).transform.position.y;
            slots[i] = new(slot.FarmKey, flags, slot.Site.NearEdge, y);
        }
        return new(HostStatusFlags, (byte)_land, slots);
    }

    internal static void CaptureHostKeepers(List<FarmPastureSync.KeeperPose> keepers, List<short> buckets, List<short> pitchforks)
    {
        keepers.Clear();
        bool paused = HostPaymentsPaused;
        foreach (Slot slot in HostSlotOrder)
        {
            if (keepers.Count == FarmPastureSync.MaxKeepers) break;
            if (!slot.HasKeeperPose || !IsLive(slot.Keeper, KeeperKind)) continue;
            short id = FarmSpecialistCitizen.TryGetDynamicNetId(slot.Keeper.gameObject);
            if (id <= 0) continue;
            byte flags = (byte)((slot.LastKeeperFacingRight ? 1 : 0) | (paused ? 2 : 0));
            keepers.Add(new(id, flags, slot.LastKeeperFrame, slot.LastKeeperX, slot.LastKeeperY));
        }
        keepers.Sort(static (a, b) => a.NetId.CompareTo(b.NetId));

        FarmSpecialistCitizen.CollectToolNetIds(KeeperKind, _layer, buckets, FarmPastureSync.MaxTools);
        FarmSpecialistCitizen.CollectToolNetIds(GroomKind, _layer, pitchforks, FarmPastureSync.MaxTools);
        buckets.Sort();
        pitchforks.Sort();
    }

    internal static byte CaptureHostPens(List<FarmPastureSync.PenActivity> pens)
    {
        pens.Clear();
        foreach (Slot slot in HostSlotOrder)
        {
            if (slot.PenRoot == null || slot.View == null) continue;
            var cycle = slot.Cycle;
            byte packed = (byte)((int)cycle.Phase | (cycle.Resting ? 8 : 0) | (slot.GroomAttackCounter << 4));
            byte flags = slot.View.StackShaken ? FarmPastureSync.PenActivity.HayStackShaken : (byte)0;
            short id = slot.HasGroomPose && IsLive(slot.Groom, GroomKind)
                ? FarmSpecialistCitizen.TryGetDynamicNetId(slot.Groom.gameObject) : (short)0;
            if (id > 0)
            {
                if (slot.LastGroomFacingRight) flags |= FarmPastureSync.PenActivity.GroomFacingRight;
                if (slot.LastGroomAtWork) flags |= FarmPastureSync.PenActivity.GroomAtWork;
                if (slot.LastGroomMoving) flags |= FarmPastureSync.PenActivity.GroomMoving;
                if (slot.LastGroomReadyAttack) flags |= FarmPastureSync.PenActivity.GroomReadyAttack;
                if (slot.LastGroomCarrying) flags |= FarmPastureSync.PenActivity.GroomCarrying;
            }
            pens.Add(new(slot.FarmKey, packed, Quantize(cycle.Progress),
                Quantize(cycle.FishFeedLeft / FarmPastureCycle.FeedFishSeconds), Quantize(slot.View.HayPileAlpha),
                id, flags, id > 0 ? slot.LastGroomX : 0f, id > 0 ? slot.LastGroomY : 0f));
        }
        var status = HostStatusFlags;
        return (byte)(((status & FarmPastureSync.Flags.Paused) != 0 ? 1 : 0)
            | ((status & FarmPastureSync.Flags.Night) != 0 ? 2 : 0));
    }

    private static byte Quantize(float normalized) => (byte)MathF.Round(Mathf.Clamp01(normalized) * byte.MaxValue);

    internal static bool TryServeRemotePurchase(FarmPastureSync.BuyKind kind, byte expectedPrice, int farmKey)
    {
        if (!NetworkBigBoss.IsOnline || !NetworkBigBoss.HasWorldAuth || !NetworkBigBoss.IsClientPresent
            || !NetworkBigBoss.HasClientCaughtUp || !PaymentsOpen(remote: true) || !Slots.TryGetValue(farmKey, out Slot slot))
            return false;

        if (kind == FarmPastureSync.BuyKind.Build)
        {
            var point = slot.Build;
            if (expectedPrice != FarmPasturePolicy.Price || point?.Payable == null || point.Payable.forceBlockPayment
                || slot.PenRoot != null || !CanOfferSign(slot.Farm) || !SiteStillAvailable(slot)) return false;
            try
            {
                if (!PreparePen(slot)) return false;
                slot.Record = FarmPasturePersistence.TryBuild(_global, _campaign, _campaignKey, _land, farmKey, slot.Site);
            }
            catch (Exception e) { Warn("remote build", e); }
            if (slot.Record == null)
            {
                RemovePen(slot);
                return false;
            }

            // Once the record exists, the receipt is approved even if a visual or save request fails.
            CancelPending(point);
            point.Payment.Settle();
            ReleasePayment(point);
            TryRun(() => RetireSignAfterCallback(slot), "retire purchased sign");
            TryRun(() => ActivatePen(slot), "activate purchased pasture");
            TryRun(() => IssueInitialTools(slot), "issue initial tools");
            TryRun(SaveAndRequestNativeSave, "save purchased pasture");
        }
        else if (kind == FarmPastureSync.BuyKind.Rebuy)
        {
            if (expectedPrice != FarmPasturePolicy.RebuyPrice || !HasLivePen(slot)
                || slot.Rebuy?.Payable == null || slot.Rebuy.Payable.forceBlockPayment) return false;
            var target = RebuyKind(slot);
            if (target == FarmSpecialistKind.None || SpawnTool(slot, target, atSign: true) == null) return false;
            TryRun(() => RefreshRebuyPayments(true), "refresh purchased tools");
            TryRun(() => _game.TriggerSave(), "save purchased tool");
        }
        else return false;

        NotifyHostDirty();
        return true;
    }

    private sealed class ClientSlot
    {
        internal readonly int FarmKey;
        internal FarmPastureSite Site;
        internal float GroundY;
        internal bool Built, SignSelected, SignInWind;
        internal PaymentPoint Build, Rebuy;
        internal SpriteRenderer Sign;
        internal CustomShopLighting SignLight, PenLight;
        internal GameObject PenRoot;
        internal FarmPastureVisuals.View View;

        internal FarmPasturePhase Phase;
        internal float Progress, FishFeedLeft, HayPileAlpha;
        internal bool Resting, StackShaken;
        internal uint LastPenVersion;
        internal short GroomNetId;
        internal byte LastAttackCounter;
        internal bool HasAttackCounter, GroomFacingRight, GroomAtWork, GroomMoving, GroomReadyAttack,
            GroomCarrying, PendingAttackTrigger;
        internal Vector3 GroomPos;

        internal ClientSlot(int farmKey) => FarmKey = farmKey;
    }

    private sealed class ClientPurchase
    {
        internal int FarmKey;
        internal FarmPastureSync.BuyKind Kind;
        internal uint RequestId;
        internal Player Player;
        internal Wallet Wallet;
        internal Transform Layer;
        internal DroppableCurrency[] Items;
    }

    private static readonly Dictionary<int, ClientSlot> ClientSlots = new();
    private static readonly List<int> ClientRemoved = new();
    private static Transform _clientLayer;
    private static SpriteRenderer _clientReference;
    private static ClientPurchase _pendingClientBuy;

    private static void TickClient()
    {
        var managers = Managers.Inst;
        var game = managers?.game;
        var layer = managers?.world?.gameLayer;
        if (FarmPastureNetwork.ClientSnapshot is not { } snapshot || layer == null
            || !layer.gameObject.activeInHierarchy || game == null
            || game.state is not (Game.State.Playing or Game.State.NetworkClientPlaying or Game.State.Menu
                or Game.State.Loading or Game.State.WaitingForP2 or Game.State.SelectingP2Appearance))
        {
            ClearClient("client-inactive");
            return;
        }

        bool active = FarmPastureNetwork.ClientActive;
        if (!active && (_pendingClientBuy == null || _clientLayer != layer || snapshot.Has(FarmPastureSync.Flags.Active)))
        {
            ClearClient("client-inactive");
            return;
        }

        if (_clientLayer != layer)
        {
            ClearClient("client-layer-changed");
            _clientLayer = layer;
            _clientReference = ZhugeVisuals.FindReferenceRenderer(layer);
            FarmPastureVisuals.Prepare(reference: _clientReference);
        }

        var slots = active ? snapshot.Slots : FarmPastureSync.Snapshot.Empty.Slots;
        bool playing = active && FarmPastureNetwork.ClientPlaying && !snapshot.Has(FarmPastureSync.Flags.Paused);
        var penState = FarmPastureNetwork.Sync.ClientPens;
        uint penVersion = FarmPastureNetwork.Sync.ClientPenVersion;
        float dt = playing && !penState.Paused ? Math.Min(Time.deltaTime, 0.1f) : 0f;
        bool night = penVersion != 0 ? penState.Night : snapshot.Has(FarmPastureSync.Flags.Night);
        var player = managers.kingdom?.playerTwo;
        Payable selected = IsClientPlayer(player) ? player.selectedPayable : null;
        float signTime = (float)AndroidUnityCompat.UnscaledSeconds();
        bool windy = signTime % 5f < 0.6f;
        var keepers = FarmPastureNetwork.Sync.ClientKeepers;
        FarmSpecialistCitizen.SyncClientTools(KeeperKind, keepers.BucketTools, layer, FarmPastureVisuals.ToolSprite(KeeperKind));
        FarmSpecialistCitizen.SyncClientTools(GroomKind, keepers.PitchforkTools, layer, FarmPastureVisuals.ToolSprite(GroomKind));
        Span<FarmSpecialistCitizen.ClientCitizenPose> poses = stackalloc FarmSpecialistCitizen.ClientCitizenPose[keepers.Keepers.Length];
        float keeperZ = FarmPastureDepthContract.ResolveKeeperDepth(layer.position.z);
        for (int i = 0; i < poses.Length; i++)
        {
            var pose = keepers.Keepers[i];
            poses[i] = new(pose.NetId, pose.Frame, pose.FacingRight, pose.X, pose.Y, keeperZ);
        }
        FarmSpecialistCitizen.SyncClientCitizens(KeeperKind, poses, layer, _clientReference,
            FarmPastureVisuals.KeeperFrame, dt, paused: !playing || (poses.Length > 0 && keepers.Keepers[0].Paused));

        Span<short> groomIds = stackalloc short[FarmPastureSync.MaxSlots];
        int nextPen = 0, groomCount = 0;
        foreach (var info in slots)
        {
            if (!ClientSlots.TryGetValue(info.FarmKey, out var slot))
                ClientSlots.Add(info.FarmKey, slot = new ClientSlot(info.FarmKey));
            UpdateClientSlot(slot, info, snapshot.Land);

            if (slot.Sign != null && slot.Sign.enabled)
            {
                bool isSelected = selected != null && selected == slot.Build.Payable;
                bool inWind = !isSelected && windy;
                if (slot.SignSelected != isSelected || slot.SignInWind != inWind)
                {
                    FarmPastureVisuals.AnimateSign(slot.Sign, signTime, isSelected);
                    (slot.SignSelected, slot.SignInWind) = (isSelected, inWind);
                }
                slot.SignLight?.Tick(playing);
            }
            if (!slot.Built || slot.View == null) continue;

            while (nextPen < penState.Pens.Length && penState.Pens[nextPen].FarmKey < slot.FarmKey) nextPen++;
            bool hasActivity = nextPen < penState.Pens.Length && penState.Pens[nextPen].FarmKey == slot.FarmKey;
            DrawClientPen(slot, hasActivity, hasActivity ? penState.Pens[nextPen] : default, penVersion, night, dt);
            if (slot.GroomNetId > 0) groomIds[groomCount++] = slot.GroomNetId;
            slot.PenLight?.Tick(playing);
        }

        foreach (var pair in ClientSlots)
        {
            bool present = false;
            foreach (var info in slots)
                if (info.FarmKey == pair.Key) { present = true; break; }
            if (present) continue;
            var slot = pair.Value;
            RemoveClientBuild(slot, retainEscrowPoint: true);
            RemoveClientPen(slot, retainEscrowPoint: true);
            if (slot.Build == null && slot.Rebuy == null) ClientRemoved.Add(pair.Key);
        }
        foreach (int key in ClientRemoved) ClientSlots.Remove(key);
        ClientRemoved.Clear();

        FarmSpecialistCitizen.SyncClientHiddenFarmers(GroomKind, groomIds.Slice(0, groomCount), layer);
        UpdateClientPaymentGates();
        if (!playing) CancelClientFloatingPayment();
    }

    private static void UpdateClientSlot(ClientSlot slot, FarmPastureSync.SlotInfo info, byte land)
    {
        bool moved = !slot.Site.SamePlacement(info.Site) || slot.GroundY != info.GroundY;
        (slot.Site, slot.GroundY, slot.Built) = (info.Site, info.GroundY, info.Built);
        if (slot.Built)
        {
            RemoveClientBuild(slot, retainEscrowPoint: true);
            if (moved || slot.PenRoot == null)
            {
                RemoveClientPen(slot, retainEscrowPoint: true);
                try
                {
                    if (_clientReference == null) _clientReference = ZhugeVisuals.FindReferenceRenderer(_clientLayer);
                    FarmPastureVisuals.Prepare(reference: _clientReference);
                    float z = _clientLayer.position.z;
                    slot.PenRoot = NewRoot("KEM_FarmPastureMirror", slot.Site.Center, slot.GroundY, _clientLayer);
                    slot.View = new FarmPastureVisuals.View(slot.PenRoot.transform, slot.Site, slot.GroundY, z, PenSeed(slot.FarmKey, land));
                    slot.PenLight = new CustomShopLighting("FarmPasture");
                    slot.PenLight.Attach(slot.PenRoot.transform, BiomeHolder.Inst?.BiomeIndex ?? -1);
                    slot.PenRoot.SetActive(true);
                }
                catch
                {
                    RemoveClientPen(slot, retainEscrowPoint: true);
                    throw;
                }
            }
            if (ClientPointMoved(slot.Rebuy, slot) && !IsPendingClientPoint(slot.Rebuy))
            {
                RemovePaymentPoint(slot.Rebuy);
                slot.Rebuy = null;
            }
            slot.Rebuy ??= CreateClientPoint(slot, rebuy: true);
            return;
        }

        if (slot.PenRoot != null || slot.Rebuy != null) RemoveClientPen(slot, retainEscrowPoint: true);
        if (ClientPointMoved(slot.Build, slot)) RemoveClientBuild(slot, retainEscrowPoint: true);
        if (slot.Build != null) return;
        try
        {
            if (_clientReference == null) _clientReference = ZhugeVisuals.FindReferenceRenderer(_clientLayer);
            FarmPastureVisuals.Prepare(reference: _clientReference);
            slot.Build = CreateClientPoint(slot, rebuy: false);
            var root = slot.Build.Root;
            slot.Sign = FarmPastureVisuals.CreateSign(root.transform, slot.Site.SignX, slot.GroundY, _clientLayer.position.z, false);
            slot.SignLight = new CustomShopLighting("FarmPastureSign");
            slot.SignLight.Attach(root.transform, BiomeHolder.Inst?.BiomeIndex ?? -1);
        }
        catch
        {
            RemoveClientBuild(slot);
            throw;
        }
    }

    private static bool ClientPointMoved(PaymentPoint point, ClientSlot slot)
        => point != null && (point.Root == null || !point.Site.SamePlacement(slot.Site) || point.GroundY != slot.GroundY);

    private static PaymentPoint CreateClientPoint(ClientSlot slot, bool rebuy)
    {
        var point = new PaymentPoint(slot.FarmKey, slot.Site, rebuy);
        try
        {
            CreatePaymentPoint(point, mirror: true, groundYOverride: slot.GroundY);
            point.Root.SetActive(true);
            return point;
        }
        catch
        {
            RemovePaymentPoint(point);
            throw;
        }
    }

    private static void DrawClientPen(ClientSlot slot, bool hasActivity, FarmPastureSync.PenActivity activity,
        uint version, bool night, float dt)
    {
        if (!hasActivity)
        {
            slot.LastPenVersion = 0;
            slot.HasAttackCounter = slot.PendingAttackTrigger = false;
            slot.GroomNetId = 0;
            slot.Progress = slot.FishFeedLeft = slot.HayPileAlpha = 0f;
            slot.Phase = FarmPasturePhase.Idle;
            slot.Resting = slot.StackShaken = false;
        }
        else if (slot.LastPenVersion != version)
        {
            slot.LastPenVersion = version;
            slot.Phase = activity.Phase;
            slot.Resting = activity.Resting;
            slot.Progress = activity.ProgressByte / 255f;
            slot.FishFeedLeft = activity.FishFeedByte * (FarmPastureCycle.FeedFishSeconds / 255f);
            slot.HayPileAlpha = activity.HayPileByte / 255f;
            slot.StackShaken = activity.Has(FarmPastureSync.PenActivity.HayStackShaken);
            bool sameGroom = slot.GroomNetId == activity.GroomNetId && activity.GroomNetId > 0;
            if (!sameGroom) slot.PendingAttackTrigger = false;
            slot.PendingAttackTrigger |= sameGroom && slot.HasAttackCounter && activity.AttackCounter != slot.LastAttackCounter;
            slot.HasAttackCounter = activity.GroomNetId > 0;
            slot.LastAttackCounter = activity.AttackCounter;
            slot.GroomNetId = activity.GroomNetId;
            slot.GroomPos = new Vector3(activity.GroomX, activity.GroomY, 0f);
            slot.GroomFacingRight = activity.Has(FarmPastureSync.PenActivity.GroomFacingRight);
            slot.GroomAtWork = activity.Has(FarmPastureSync.PenActivity.GroomAtWork);
            slot.GroomMoving = activity.Has(FarmPastureSync.PenActivity.GroomMoving);
            slot.GroomReadyAttack = activity.Has(FarmPastureSync.PenActivity.GroomReadyAttack);
            slot.GroomCarrying = activity.Has(FarmPastureSync.PenActivity.GroomCarrying);
        }
        else if (dt > 0f)
        {
            if (!slot.Resting)
                slot.Progress = Math.Min(1f, slot.Progress + dt / FarmPastureCycle.Duration(slot.Phase));
            slot.FishFeedLeft = Math.Max(0f, slot.FishFeedLeft - dt);
        }

        bool triggerAttack = dt > 0f && slot.PendingAttackTrigger;
        if (triggerAttack || !slot.GroomAtWork) slot.PendingAttackTrigger = false;
        slot.View.DrawClientGroom(slot.GroomNetId > 0, slot.GroomPos, slot.GroomFacingRight, slot.GroomAtWork,
            slot.GroomMoving, slot.GroomReadyAttack, triggerAttack, slot.GroomCarrying, dt);
        slot.View.DrawClient(slot.Phase, slot.Progress, slot.Resting, slot.FishFeedLeft, night, slot.StackShaken, slot.HayPileAlpha, dt);
    }

    private static bool IsClientPlayer(Player player)
        => player != null && player.hasLocalAuthority && player.playerId == FarmPastureSync.PlayerOne;

    private static bool CanClientBuy(PaymentPoint point)
        => point?.Payable != null && _pendingClientBuy == null && FarmPastureNetwork.ClientActive && FarmPastureNetwork.ClientPlaying
            && _clientLayer != null && Managers.Inst?.world?.gameLayer == _clientLayer
            && FarmPastureNetwork.ClientSnapshot?.CanPay(point.BuyKind, point.FarmKey) == true;

    private static bool CanClientPay(PaymentPoint point, Player player)
        => IsClientPlayer(player) && point.Root != null && point.Root.activeInHierarchy && CanClientBuy(point)
            && point.Payable.Price == point.Price
            && (player._payState != Player.PayState.Completed || (player._completingPayable == point.Payable
                && Floating(player) == point.Price));

    private static bool IsPendingClientPoint(PaymentPoint point)
        => point != null && _pendingClientBuy is { } held && held.FarmKey == point.FarmKey && held.Kind == point.BuyKind;

    private static void UpdateClientPaymentGates()
    {
        foreach (var slot in ClientSlots.Values)
        {
            Update(slot.Build);
            Update(slot.Rebuy);
        }

        static void Update(PaymentPoint point)
        {
            if (point?.Payable == null) return;
            bool blocked = !CanClientBuy(point);
            if (point.Payable.forceBlockPayment == blocked) return;
            point.Payable.forceBlockPayment = blocked;
            if (blocked) CancelClientFloatingPayment(point.Payable);
        }
    }

    internal static void BeginClientPurchase(Payable payable)
    {
        if (!FarmPastureNetwork.IsOnlineClient || payable == null || !Payables.TryGetValue(payable.Pointer, out var point)
            || !point.ClientMirror) return;
        Player player = null;
        try
        {
            player = payable.interactingPlayer;
            if (!IsClientPlayer(player)) player = Managers.Inst?.kingdom?.playerTwo;
            if (!IsClientPlayer(player) || player._completingPayable != payable
                || player._payState != Player.PayState.Completed || TryHoldClientCurrency(point, player)) return;
        }
        catch (Exception e) { Warn("hold client currency", e); }

        if (IsClientPlayer(player) && player._completingPayable == payable && Floating(player) > 0)
            TryRun(() => RefundClient(player), "refund client purchase");
    }

    private static bool TryHoldClientCurrency(PaymentPoint point, Player player)
    {
        if (!CanClientPay(point, player) || point.Payable.Currency != CurrencyType.Coins) return false;
        var floating = player._floatingCurrency;
        int price = point.Price;
        if (floating == null || floating.Count != price) return false;
        var items = new DroppableCurrency[price];
        for (int i = 0; i < price; i++)
        {
#if MONO
            var item = floating[i] as DroppableCurrency;
#else
            var item = floating[i]?.TryCast<DroppableCurrency>();
#endif
            if (item == null || item.CurrencyType != CurrencyType.Coins) return false;
            items[i] = item;
        }

        var pending = new ClientPurchase
        {
            Kind = point.BuyKind, FarmKey = point.FarmKey, Player = player, Wallet = player.wallet, Layer = _clientLayer, Items = items,
        };
        if (!FarmPastureNetwork.TryBeginClientBuy(pending.Kind, (byte)price, pending.FarmKey, out pending.RequestId)) return false;
        try { floating.Clear(); }
        catch
        {
            FarmPastureNetwork.CancelClientBuy();
            throw;
        }
        _pendingClientBuy = pending;
        UpdateClientPaymentGates();
        return true;
    }

    internal static void ApplyClientBuyOutcome(FarmPastureSync.BuyStatus status, uint reqId)
    {
        var pending = _pendingClientBuy;
        if (pending == null || pending.RequestId != reqId) return;
        _pendingClientBuy = null;
        if (status == FarmPastureSync.BuyStatus.Approved)
        {
            foreach (var item in pending.Items)
                if (item != null) TryRun(() => item.PayableTransactionComplete(), "settle client coin");
            return;
        }

        bool sameLayer = pending.Layer != null && pending.Layer.gameObject.activeInHierarchy
            && Managers.Inst?.world?.gameLayer == pending.Layer;
        int missing = 0;
        foreach (var item in pending.Items)
        {
            if (item != null && sameLayer) TryRun(() => item.DropFromIndicator(), "refund client coin");
            else missing++;
        }
        if (missing > 0)
        {
            var wallet = pending.Wallet != null ? pending.Wallet : pending.Player?.wallet;
            if (wallet != null) wallet.AddCurrency(CurrencyType.Coins, missing);
        }
    }

    private static void RefundClient(Player player)
    {
        player.CancelTransaction();
        player.DropFloatingCurrency();
    }

    private static void DetachClientPayable(Payable payable)
    {
        var player = Managers.Inst?.kingdom?.playerTwo;
        if (IsClientPlayer(player))
        {
            bool completing = player._completingPayable == payable;
            bool selected = player.selectedPayable == payable;
            if (completing || (selected && player._completingPayable == null
                && (player._payState != Player.PayState.None || Floating(player) > 0)))
                RefundClient(player);
            if (completing) player._completingPayable = null;
            if (player.selectedPayable == payable) player.DeselectPayable();
        }
        if (payable.interactingPlayer != null) payable.interactingPlayer = null;
    }

    private static void CancelClientFloatingPayment(Payable only = null)
    {
        var player = Managers.Inst?.kingdom?.playerTwo;
        if (!IsClientPlayer(player) || Floating(player) <= 0) return;
        var target = player._payState == Player.PayState.Completed ? player._completingPayable : player.selectedPayable;
        if (target != null && (only != null ? target == only
                : Payables.TryGetValue(target.Pointer, out var point) && point.ClientMirror)) RefundClient(player);
    }

    private static void RemoveClientBuild(ClientSlot slot, bool retainEscrowPoint = false)
    {
        if (slot.Build == null) return;
        if (retainEscrowPoint && IsPendingClientPoint(slot.Build))
        {
            if (slot.Sign != null && slot.Sign.enabled) slot.Sign.enabled = false;
            return;
        }
        RemovePaymentPoint(slot.Build, slot.SignLight);
        slot.Build = null;
        slot.Sign = null;
        slot.SignLight = null;
        slot.SignSelected = slot.SignInWind = false;
    }

    private static void RemoveClientPen(ClientSlot slot, bool retainEscrowPoint = false)
    {
        if (slot.Rebuy != null && (!retainEscrowPoint || !IsPendingClientPoint(slot.Rebuy)))
        {
            RemovePaymentPoint(slot.Rebuy);
            slot.Rebuy = null;
        }
        if (slot.PenRoot != null || slot.PenLight != null) DestroyRoot(slot.PenRoot, slot.PenLight);
        slot.PenRoot = null;
        slot.PenLight = null;
        slot.View = null;
        slot.LastPenVersion = 0;
        slot.GroomNetId = 0;
        slot.HasAttackCounter = slot.PendingAttackTrigger = false;
    }

    internal static void ClearClient(string reason)
    {
        if (ReferenceEquals(_clientLayer, null) && ClientSlots.Count == 0 && _pendingClientBuy == null) return;
        TryRun(FarmPastureNetwork.CancelClientBuy, "cancel client purchase");
        foreach (var slot in ClientSlots.Values)
        {
            RemoveClientBuild(slot);
            RemoveClientPen(slot);
        }
        ClientSlots.Clear();
        ClientRemoved.Clear();
        FarmSpecialistCitizen.ClearClient(KeeperKind);
        FarmSpecialistCitizen.ClearClient(GroomKind);
        FarmPastureVisuals.Clear();
        _clientLayer = null;
        _clientReference = null;
    }

    private static void TryRun(Action action, string stage)
    {
        try { action(); }
        catch (Exception e) { Warn(stage, e); }
    }
#endif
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
