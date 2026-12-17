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
    }

    private sealed class PaymentPoint
    {
        internal readonly Slot Slot;
        internal readonly bool Rebuy;
        internal readonly FarmPasturePayment Payment = new();
        internal GameObject Root;
        internal NetworkPostbox Postbox;
        internal CRPCHeader Header;
        internal PayableComponent Payable;
        internal IntPtr Owner, PayablePointer;
        internal Il2CppSystem.Action<Player> PayCallback, StartCallback;
        internal Player Payer;
        internal FarmSpecialistKind Target;

        internal PaymentPoint(Slot slot, bool rebuy) => (Slot, Rebuy) = (slot, rebuy);
        internal int Price => Rebuy ? FarmPasturePolicy.RebuyPrice : FarmPasturePolicy.Price;
    }

    private static readonly Dictionary<int, Slot> Slots = new();
    private static readonly Dictionary<IntPtr, PaymentPoint> Owners = new();
    private static readonly Dictionary<IntPtr, Slot> Payables = new();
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
        EnsureInstalled();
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
        bool playing = state == Game.State.Playing && Time.timeScale > 0f;
        bool saving = IslandSaveData.isSavingGame;
        if (state == Game.State.Loading && !saving && !IslandSaveData.poppingObjectsToScene
            && !Level.isGenerating && !_toolsPrebound && CampaignSaveData.current != null)
            RestoreSavedToolsEarly();
        bool signsWereBlocked = _signsBlocked;
        if (playing && !saving && now >= _nextScan)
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
        if (saving) CancelPendingTransactions();
        for (int i = PendingPayments.Count - 1; i >= 0; i--)
            ReleaseFinishedPayment(PendingPayments[i]);

        float dt = playing && !saving ? Math.Min(Time.deltaTime, 0.1f) : 0f;
        if (dt > 0f && PenSlots.Count > 0) TickPens(managers, dt, now);
        if (PenSlots.Count > 0) RefreshRebuyPayments(playing && !saving);

        if (SignSlots.Count == 0) return;

        bool blocked = !playing || saving;
        // Scan may initialize a new sign after a blocked period. Existing signs still need the transition.
        if (blocked != _signsBlocked || blocked != signsWereBlocked)
        {
            _signsBlocked = blocked;
            _nextSignTick = 0d;
            foreach (Slot slot in SignSlots)
                if (slot.Build?.Payable != null) slot.Build.Payable.forceBlockPayment = blocked;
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

    private static bool SameIsland(Game game, World world, Transform layer, GlobalSaveData global)
        => game != null && game == _game && world == _world && layer != null && layer == _layer
            && global != null && global.Pointer == _global?.Pointer && global.currentCampaign == _campaignSlot
            && global.currentChallenge == _challenge && game.currentLand == _land && _campaign != null
            && CampaignSaveData.current?.Pointer == _campaign.Pointer;

    private static void TickPens(Managers managers, float dt, double now)
    {
        _animationTime = (_animationTime + dt) % 60f;
        if (now >= _nextThreatScan)
        {
            _nextThreatScan = now + 0.18d;
            ZhugeLiumaRuntime.ReadThreats(_layer, Threats);
        }

        var director = managers.director;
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
        slot.KeeperAtWork = atWork && !FarmSpecialistCitizen.IsKnockedBack(farmer);
        return slot.KeeperAtWork;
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
        slot.View.DrawGroom(farmer.transform.position, speed, facing, slot.GroomAtWork, hay);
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
            slot.KeeperAtWork = false;
            slot.KeeperLeisureCenter = null;
        }
        else
        {
            slot.Groom = farmer;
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
        if (!_rebound || _campaignKey == null || !Enabled || _layer == null) return false;
        var managers = Managers.Inst;
        var game = managers?.game;
        if (game == null || game.state != Game.State.Playing) return false;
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
            FarmSpecialistCitizen.UpdateCitizenPose(farmer, FarmPastureVisuals.KeeperFrame(0),
                farmer.transform.localScale.x > 0f, position.x, position, 0f);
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
        bool open = playing && PaymentsOpen() && (IsLocal(_kingdom.playerOne) || IsLocal(_kingdom.playerTwo));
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
            if (wasBlocked != blocked) point.Payable.forceBlockPayment = blocked;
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
            slot.Build = new PaymentPoint(slot, rebuy: false);
            CreatePaymentPoint(slot.Build);
            var root = slot.Build.Root;
            slot.Sign = FarmPastureVisuals.CreateSign(root.transform, slot.Site.SignX, root.transform.position.y,
                _layer.position.z, false);
            slot.SignLight = new CustomShopLighting("FarmPastureSign");
            slot.SignLight.Attach(root.transform, BiomeHolder.Inst?.BiomeIndex ?? -1);
            root.SetActive(true);
            Payables[slot.Build.PayablePointer] = slot;
            SignSlots.Add(slot);
            bool blocked = _game.state != Game.State.Playing || Time.timeScale <= 0f || IslandSaveData.isSavingGame;
            slot.Build.Payable.forceBlockPayment = blocked;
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

    private static void CreatePaymentPoint(PaymentPoint point)
    {
#if IL2CPP
        if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(FarmPasturePayOwner)))
            ClassInjector.RegisterTypeInIl2Cpp(typeof(FarmPasturePayOwner),
                new RegisterTypeOptions { Interfaces = new[] { typeof(IPayableComponentOwner) } });
#endif
        var slot = point.Slot;
        float groundY = ResolveGroundY(slot.Site.SignX, slot.Farm.transform.position.y);
        point.Root = NewRoot(point.Rebuy ? "KEM_FarmPastureRebuy" : "KEM_FarmPastureSign", slot.Site.SignX, groundY);
        point.Root.AddComponent<CRPCStamp>();
        var payOwner = point.Root.AddComponent<FarmPasturePayOwner>();
        point.Owner = payOwner.Pointer;
        point.PayCallback = (Il2CppSystem.Action<Player>)((Player player) => Complete(point, player));
        point.StartCallback = (Il2CppSystem.Action<Player>)((Player player) => Start(point, player));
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
#if MONO
        payable.OnTransactionStartedCallback += point.StartCallback;
#else
        payable.add_OnTransactionStartedCallback(point.StartCallback);
#endif
        if (owner.OnPay == null || owner.CanPay(null) || owner.IsLocked(null, out var reason)
            || reason != LockIndicator.LockReason.NotLocked)
            throw new InvalidOperationException("Pasture payment owner interface mismatch");

        point.Postbox = NetworkPostbox.Instance;
        if (point.Postbox == null) throw new InvalidOperationException("Pasture payment postbox unavailable");
        point.Header = point.Postbox.RegisterObject(point.Root, CRPCType.SemiStatic);
        if (!HeaderMatches(point)) throw new InvalidOperationException("Pasture payment header mismatch");
        point.PayablePointer = payable.Pointer;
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
            && (player == _kingdom.playerOne || player == _kingdom.playerTwo);

    internal static Il2CppSystem.Action<Player> PayCallback(IntPtr owner)
        => Owners.TryGetValue(owner, out var point) ? point.PayCallback : null;

    internal static bool CanPay(IntPtr owner, Player player)
    {
        try
        {
            if (!IsLocal(player) || !Owners.TryGetValue(owner, out var point)
                || point.Payment.Settled || !PaymentsOpen() || point.Root == null || !point.Root.activeInHierarchy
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

    private static bool PaymentsOpen()
    {
        if (_campaignKey == null || !Enabled || _game == null || _game.state != Game.State.Playing
            || Time.timeScale <= 0f || IslandSaveData.isSavingGame || !_game.CanSave) return false;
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
                point.Payable.forceBlockPayment = true;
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
        slot.Build.Payable.forceBlockPayment = true;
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
        for (int i = PendingPayments.Count - 1; i >= 0; i--)
            CancelPending(PendingPayments[i]);
    }

    private static void BlockPayments()
    {
        foreach (Slot slot in SignSlots)
            if (slot.Build?.Payable != null) slot.Build.Payable.forceBlockPayment = true;
        foreach (Slot slot in PenSlots)
            if (slot.Rebuy?.Payable != null) slot.Rebuy.Payable.forceBlockPayment = true;
        _signsBlocked = true;
        CancelPendingTransactions();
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
        Payables.Remove(slot.Build.PayablePointer);
        SignSlots.Remove(slot);
        RetiredSigns.Remove(slot);
        if (_selectedOne == slot) _selectedOne = null;
        if (_selectedTwo == slot) _selectedTwo = null;
        RemovePaymentPoint(slot.Build, slot.SignLight);
        slot.Build = null;
        slot.SignLight = null;
        slot.Sign = null;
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
        try { Deregister(point); }
        catch (Exception e) { Warn("deregister payable", e); }
        DestroyRoot(point.Root, light);
        ReleasePayment(point);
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
        PendingPayments.Clear();
        RetiredSigns.Clear();
        Removed.Clear();

        _selectedOne = _selectedTwo = null;
        _signsBlocked = false;
        _nextSignTick = 0d;
    }

    internal static void Clear(string reason)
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
