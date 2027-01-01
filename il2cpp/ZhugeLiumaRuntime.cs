#if !ZHUGE_CORE_ONLY
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomEnhancedMod;

internal static class ZhugeLiumaRuntime
{
    private const float ScanInterval = 0.35f;
    private const float ThreatInterval = 0.12f;
    private const float TravelSpeed = 6f;
    private const float TurnDuration = 0.26f;

    private enum Stage { Idle, ToPickup, ToDepot, Delivering, UnloadingBarrels, UnloadingMaterials, Retreating }

    private sealed class BarrelCargo
    {
        internal RollableOilBarrel Barrel;
        internal PayableWorkshopBarrel Workshop;
        internal Rigidbody2D Body;
        internal bool Simulated;
        internal bool Enabled;
        internal (Collider2D Component, bool Enabled)[] Colliders;
        internal (SpriteRenderer Component, bool Enabled)[] Renderers;
    }

    private sealed class ToolCargo
    {
        internal DroppableTool Tool;
        internal int InstanceId;
        internal float OriginalZ;
        internal PickUpPolicy Friendly;
        internal PickUpPolicy Enemy;
        internal Collider2D Collider;
        internal bool ColliderEnabled;
        internal Collider2D PhysicalCollider;
        internal bool PhysicalColliderEnabled;
        internal Rigidbody2D Body;
        internal bool Simulated;
    }

    private static readonly List<RollableOilBarrel> BarrelCandidates = new();
    private static readonly List<RollableOilBarrel> Pickups = new(ZhugeLiumaPolicy.MaxBarrels);
    private static readonly List<BarrelCargo> Barrels = new(ZhugeLiumaPolicy.MaxBarrels);
    private static readonly Dictionary<int, DroppableTool> EnabledTools = new();
    private static readonly List<float> Threats = new();
    private static readonly SpriteRenderer[] Wagons = new SpriteRenderer[ZhugeLiumaPolicy.MaxBarrels];

    private static Kingdom _kingdom;
    private static Transform _layer;
    private static GameObject _root;
    private static SpriteRenderer _head;
    private static SpriteRenderer _referenceRenderer;
    private static ZhugeWorldTimeSnapshot _snap;
    private static Stage _stage, _resumeStage;
    private static ZhugeLiumaJob _job;
    private static RollableOilBarrel _pickupBarrel;
    private static Catapult _catapult;
    private static DroppableTool _pickupTool;
    private static ToolCargo _tool;
    private static WorkableBuilding _building;
    private static ConstructionBuildingComponent _construction;
    private static ZhugeLiumaMaterialUnload _materialUnload;
    private static float? _leftWallX, _rightWallX, _toolDropX;
    private static float _x, _clock, _nextScan, _nextThreatScan, _nextUnload, _turnRemaining, _brakeUntil;
    private static int _side, _retreatSide;
    private static bool _moving, _facingRight;

#if BIE || (ANDROID && IL2CPP)
    private static byte _lastHeadFrame, _lastWagonCount;
    private static readonly byte[] LastWagonFrames = new byte[ZhugeSync.MaxLiumaBarrels];

    private sealed class ClientBarrel
    {
        internal short NetId;
        internal RollableOilBarrel Native;
        internal Rigidbody2D Body;
        internal bool Simulated;
        internal (SpriteRenderer Component, bool Enabled)[] Renderers;
    }

    private static readonly List<ClientBarrel> ClientBarrels = new(ZhugeSync.MaxLiumaBarrels);
    private static readonly SpriteRenderer[] ClientWagons = new SpriteRenderer[ZhugeSync.MaxLiumaBarrels];
    private static ToolCargo _clientTool;
    private static short _clientToolNetId;
    private static Transform _clientLayer;
    private static SpriteRenderer _clientHead;
    private static float _clientX;
#endif

    internal static bool IsCarriedBarrel(RollableOilBarrel barrel)
    {
        for (int i = 0; i < Barrels.Count; i++)
            if (Barrels[i].Barrel == barrel) return true;
        return false;
    }

    internal static bool IsCarriedTool(Droppable tool)
        => tool != null && (
#if BIE || (ANDROID && IL2CPP)
            _clientTool?.Tool == tool ||
#endif
            (_tool != null && _tool.Tool == tool && _tool.InstanceId == tool.GetInstanceID()));

    internal static void OnDroppableEnabled(Droppable droppable)
    {
        if (droppable == null) return;
        DroppableTool tool = droppable.TryCast<DroppableTool>();
        if (tool != null) EnabledTools[tool.GetInstanceID()] = tool;
    }

    internal static void OnDroppableDisabled(Droppable droppable)
    {
        if (droppable == null) return;
        EnabledTools.Remove(droppable.GetInstanceID());
#if BIE || (ANDROID && IL2CPP)
        if (_clientTool?.Tool == droppable) RestoreClientTool();
#endif
        if (_tool == null || !IsCarriedTool(droppable)) return;
        var transform = droppable.transform;
        var position = transform.position;
        position.z = _tool.OriginalZ;
        ZhugeVisuals.SetPosition(transform, position);
        // Native OnDisable resets the policy and OnEnable resets the physics for the next pooled life.
        _tool = null;
    }

    internal static bool TryGetTrainPose(out float trainX, out bool movingRight)
    {
        trainX = _x;
        movingRight = _facingRight;
        return _root != null;
    }

    internal static void Tick(in ZhugeWorldTimeSnapshot snap, Transform layer, Kingdom kingdom, bool enabledAndUnlocked)
    {
        if (!enabledAndUnlocked || !snap.InPlayableWorld || !snap.HasWorldAuth
            || kingdom == null || layer == null || !layer.gameObject.activeInHierarchy || !ValidGround(in snap))
        {
            bool disabledMidGame = !enabledAndUnlocked && snap.InPlayableWorld && snap.HasWorldAuth
                && _kingdom != null && kingdom == _kingdom && layer != null && _layer == layer && layer.gameObject.activeInHierarchy;
            Clear(disabledMidGame ? "feature-disabled" : "context-inactive", flushOnDisable: disabledMidGame);
            return;
        }

        if (_kingdom != kingdom || _layer != layer)
        {
            Clear("world-changed");
            _kingdom = kingdom;
            _layer = layer;
            _x = ClampGround(snap.CampfireX, snap.GroundMinX, snap.GroundMaxX);
            _facingRight = true;
        }
        _snap = snap;
        if (snap.IsSaving || !snap.IsPlaying || !float.IsFinite(snap.DeltaTime) || snap.DeltaTime <= 0f) return;

        float dt = MathF.Min(snap.DeltaTime, 0.1f);
        _clock += dt;
        _moving = false;
        if (_clock >= _nextThreatScan)
        {
            _nextThreatScan = _clock + ThreatInterval;
            ReadThreats(layer, Threats);
        }
        bool safeDay = !ZhugeLiumaPolicy.MustRetreat(snap.IsDaytime, snap.IsRedMoon,
            snap.CurrentHour, snap.DayEndHour, false);
        if (_clock >= _nextScan)
        {
            _nextScan = _clock + ScanInterval;
            _leftWallX = FindIntactWallX(kingdom, Side.Left);
            _rightWallX = FindIntactWallX(kingdom, Side.Right);
            if (_stage == Stage.Idle && safeDay) StartJob();
            if (_tool != null && !_toolDropX.HasValue) _toolDropX = FindToolDropX();
        }

        ValidateJob();
        Stage travelStage = _stage == Stage.Retreating ? _resumeStage : _stage;
        float targetX = Destination(travelStage);
        if (_stage != Stage.Retreating && (!safeDay || RouteThreatened(targetX)))
        {
            _resumeStage = _stage;
            if (_resumeStage == Stage.UnloadingMaterials && !_materialUnload.Finished)
            {
                _materialUnload = default;
                _resumeStage = Stage.Delivering;
            }
            _retreatSide = ZhugeLiumaPolicy.SideOf(_x, snap.CampfireX);
            _stage = Stage.Retreating;
        }

        if (_stage == Stage.Retreating)
        {
            float refuge = ZhugeLiumaPolicy.RefugeX(_x, snap.CampfireX, _retreatSide, WallX(_retreatSide), WagonCount);
            if (MoveTo(refuge, dt) && safeDay && !RouteThreatened(targetX)) _stage = _resumeStage;
        }
        else
        {
            Advance(targetX, dt);
        }
        Render();
    }

    private static void StartJob()
    {
        BarrelCandidates.Clear();
        RollableOilBarrel seed = null;
        WorkableBuilding building = null;
        float barrelDistance = float.PositiveInfinity, buildingDistance = float.PositiveInfinity;
        var work = _kingdom.GetTotalWork();
        if (work != null)
        {
            foreach (Workable item in work)
            {
                if (item == null) continue;
                var barrel = item.TryCast<RollableOilBarrel>();
                if (BarrelAvailable(barrel))
                {
                    BarrelCandidates.Add(barrel);
                    float x = barrel.transform.position.x;
                    float distance = MathF.Abs(x - _x);
                    if (distance < barrelDistance && !RouteThreatened(x)
                        && !RouteThreatened(x, barrel.targetCatapult.transform.position.x))
                    {
                        seed = barrel;
                        barrelDistance = distance;
                    }
                }
                else if (barrel == null)
                {
                    var candidate = item.TryCast<WorkableBuilding>();
                    if (!BuildingAvailable(candidate)) continue;
                    float x = candidate.transform.position.x;
                    int side = ZhugeLiumaPolicy.SideOf(x, _snap.CampfireX);
                    float frontier = WallX(side) ?? (_snap.CampfireX + side * 12f);
                    float distance = MathF.Abs(x - _x);
                    if ((x - frontier) * side >= -0.5f && distance < buildingDistance && !RouteThreatened(x))
                    {
                        building = candidate;
                        buildingDistance = distance;
                    }
                }
            }
        }

        DroppableTool tool = seed == null ? FindTool() : null;
        _job = ZhugeLiumaPolicy.ChooseJob(seed != null, tool != null, building != null);
        switch (_job)
        {
            case ZhugeLiumaJob.Barrels:
                _catapult = seed.targetCatapult;
                _side = (int)seed.side;
                ChooseBatch(seed);
                _pickupBarrel = seed;
                _stage = Stage.ToPickup;
                break;
            case ZhugeLiumaJob.Tool:
                _pickupTool = tool;
                _side = ZhugeLiumaPolicy.SideOf(tool.transform.position.x, _snap.CampfireX);
                _stage = Stage.ToPickup;
                break;
            case ZhugeLiumaJob.Materials:
                _building = building;
                _construction = building._constructionBuilding;
                _side = ZhugeLiumaPolicy.SideOf(building.transform.position.x, _snap.CampfireX);
                _stage = Stage.ToDepot;
                break;
        }
        BarrelCandidates.Clear();
    }

    private static void ChooseBatch(RollableOilBarrel seed)
    {
        Pickups.Clear();
        float from = seed.transform.position.x;
        for (int count = 1; count < ZhugeLiumaPolicy.MaxBarrels; count++)
        {
            RollableOilBarrel closest = null;
            float nearest = float.PositiveInfinity;
            foreach (var barrel in BarrelCandidates)
            {
                if (barrel == seed || Pickups.Contains(barrel)
                    || !ZhugeLiumaPolicy.CanJoinBarrelBatch(count, _side, (int)barrel.side, barrel.targetCatapult == _catapult))
                    continue;
                float distance = MathF.Abs(barrel.transform.position.x - from);
                if (distance < nearest && !RouteThreatened(from, barrel.transform.position.x))
                {
                    closest = barrel;
                    nearest = distance;
                }
            }
            if (closest == null) break;
            Pickups.Add(closest);
            from = closest.transform.position.x;
        }
    }

    private static void Advance(float targetX, float dt)
    {
        if (_stage == Stage.Idle || !MoveTo(targetX, dt)) return;
        switch (_stage)
        {
            case Stage.ToPickup:
                if (_job == ZhugeLiumaJob.Barrels)
                {
                    if (BarrelAvailable(_pickupBarrel) && _pickupBarrel.targetCatapult == _catapult)
                        LoadBarrel(_pickupBarrel);
                    NextBarrel();
                }
                else if (ToolAvailable(_pickupTool))
                {
                    LoadTool(_pickupTool);
                    _pickupTool = null;
                    _toolDropX = FindToolDropX();
                    _stage = Stage.Delivering;
                }
                else ResetJob();
                break;
            case Stage.ToDepot:
                _stage = Stage.Delivering;
                break;
            case Stage.Delivering:
                if (_job == ZhugeLiumaJob.Barrels)
                {
                    if (!_catapult.IsMoving())
                    {
                        _stage = Stage.UnloadingBarrels;
                        _nextUnload = _clock;
                    }
                }
                else if (_job == ZhugeLiumaJob.Tool)
                {
                    if (!_toolDropX.HasValue) break;
                    // Recheck the strip at the drop point in case a shop or wall was built en route.
                    _toolDropX = FindToolDropX();
                    if (_toolDropX.HasValue && ZhugeTimeMath.NearZero(_toolDropX.Value - _x))
                    {
                        ReleaseTool(_toolDropX.Value, _snap.GroundTopY);
                        ResetJob();
                    }
                }
                else
                {
                    _materialUnload = default;
                    _stage = Stage.UnloadingMaterials;
                }
                break;
            case Stage.UnloadingBarrels:
                if (_clock >= _nextUnload && !_catapult.IsMoving()) UnloadBarrel();
                break;
            case Stage.UnloadingMaterials:
                if (_materialUnload.Advance(dt, NetworkBigBoss.HasWorldAuth && CurrentConstruction()))
                {
                    _nextUnload = _clock + ZhugeLiumaPolicy.BarrelUnloadInterval;
                    _construction.IncrementBuild(2);
                }
                if (_materialUnload.Finished && _clock >= _nextUnload) ResetJob();
                break;
        }
    }

    private static void NextBarrel()
    {
        _pickupBarrel = null;
        while (Pickups.Count > 0)
        {
            var next = Pickups[0];
            Pickups.RemoveAt(0);
            if (!BarrelAvailable(next) || next.targetCatapult != _catapult) continue;
            _pickupBarrel = next;
            return;
        }
        if (Barrels.Count > 0) _stage = Stage.Delivering;
        else ResetJob();
    }

    private static void ValidateJob()
    {
        if (_job == ZhugeLiumaJob.Barrels)
        {
            if (!ValidCatapult(_catapult, _side))
            {
                FlushAllCargoToGroundForSave(_layer, _kingdom, _snap.GroundMinX, _snap.GroundMaxX);
                return;
            }
            for (int i = Barrels.Count - 1; i >= 0; i--)
            {
                BarrelCargo cargo = Barrels[i];
                if (InLayer(cargo.Barrel) && cargo.Barrel._parentWorkshop == cargo.Workshop
                    && InLayer(cargo.Workshop) && cargo.Barrel.targetCatapult == _catapult && (int)cargo.Barrel.side == _side)
                    continue;
                ReleaseBarrel(i, ClampGround(ZhugeLiumaPolicy.WagonX(_x, _facingRight, i)), _snap.GroundTopY);
                RestoreBarrelWork(cargo.Barrel, _kingdom);
            }
            if (Barrels.Count == 0 && _pickupBarrel == null && Pickups.Count == 0) ResetJob();
            if (_stage == Stage.ToPickup && !InLayer(_pickupBarrel)) NextBarrel();
        }
        else if (_job == ZhugeLiumaJob.Tool && _tool == null && !InLayer(_pickupTool)) ResetJob();
        else if (_job == ZhugeLiumaJob.Materials && !_materialUnload.Finished && !CurrentConstruction()) ResetJob();
    }

    private static float Destination(Stage stage)
        => stage switch
        {
            Stage.ToPickup when _job == ZhugeLiumaJob.Barrels && _pickupBarrel != null => _pickupBarrel.transform.position.x,
            Stage.ToPickup when _pickupTool != null => _pickupTool.transform.position.x,
            Stage.ToDepot => _snap.CampfireX + _side * 2f,
            Stage.Delivering or Stage.UnloadingBarrels when _job == ZhugeLiumaJob.Barrels && _catapult != null
                => _catapult.transform.position.x - _side * 0.65f,
            Stage.Delivering when _job == ZhugeLiumaJob.Tool => _toolDropX ?? _snap.CampfireX,
            Stage.Delivering or Stage.UnloadingMaterials when _building != null => _building.transform.position.x,
            _ => _x,
        };

    private static bool MoveTo(float destination, float dt)
    {
        float target = ClampGround(destination);
        if (ZhugeTimeMath.NearZero(target - _x)) return true;
        bool right = target > _x;
        if (_facingRight != right)
        {
            if (_turnRemaining <= 0f) _turnRemaining = TurnDuration;
            _turnRemaining -= dt;
            if (_turnRemaining <= 0f) _facingRight = right;
            return false;
        }
        _turnRemaining = 0f;
        _x = Mathf.MoveTowards(_x, target, TravelSpeed * dt);
        if (!ZhugeTimeMath.NearZero(target - _x))
        {
            _moving = true;
            return false;
        }
        _brakeUntil = _clock + 0.16f;
        return true;
    }

    private static bool BarrelAvailable(RollableOilBarrel barrel)
    {
        if (!InLayer(barrel) || !barrel.enabled || barrel._delivered || !InLayer(barrel._parentWorkshop)
            || barrel.CurrentActors == null || barrel.CurrentActors.Count != 0 || !_kingdom.CheckWork(barrel)) return false;
        Catapult target = barrel.targetCatapult;
        int side = (int)barrel.side;
        return ValidCatapult(target, side) && ZhugeLiumaPolicy.CanTakeBarrel(barrel.transform.position.x,
            target.transform.position.x, barrel.targetCatapultDistance, _snap.CampfireX, side);
    }

    private static bool ValidCatapult(Catapult catapult, int side)
        => InLayer(catapult) && catapult.enabled && (int)catapult.side == side
            && ZhugeLiumaPolicy.SideOf(catapult.transform.position.x, _snap.CampfireX) == side;

    private static bool BuildingAvailable(WorkableBuilding building)
        => building != null && building._constructionBuilding != null && _kingdom.CheckWork(building)
            && building.UnderConstruction && building.transform.IsChildOf(_layer);

    private static bool CurrentConstruction()
        => BuildingAvailable(_building) && _building._constructionBuilding == _construction;

    private static void LoadBarrel(RollableOilBarrel barrel)
    {
        var colliders = barrel.GetComponentsInChildren<Collider2D>(true);
        var cargo = new BarrelCargo
        {
            Barrel = barrel, Workshop = barrel._parentWorkshop, Body = barrel._rigidbody, Enabled = barrel.enabled,
            Colliders = new (Collider2D, bool)[colliders.Length], Renderers = CaptureRenderers(barrel),
        };
        for (int i = 0; i < colliders.Length; i++) cargo.Colliders[i] = (colliders[i], colliders[i].enabled);
        if (cargo.Body != null) cargo.Simulated = ReadBodySimulated(cargo.Body);

        Barrels.Add(cargo);
        _kingdom.RemoveWork(barrel);
        _kingdom.ReassignWork();
        barrel.enabled = false;
        if (barrel._playingEmitter != null)
        {
            barrel._playingEmitter.Stop();
            barrel._playingEmitter = null;
        }
        foreach (var collider in cargo.Colliders) collider.Component.enabled = false;
        SuspendBody(cargo.Body);
        SetBarrelRenderers(cargo.Renderers, hidden: true);
    }

    private static (SpriteRenderer Component, bool Enabled)[] CaptureRenderers(RollableOilBarrel barrel)
    {
        var renderers = barrel.GetComponentsInChildren<SpriteRenderer>(true);
        var state = new (SpriteRenderer, bool)[renderers.Length];
        for (int i = 0; i < renderers.Length; i++) state[i] = (renderers[i], renderers[i].enabled);
        return state;
    }

    private static void SetBarrelRenderers((SpriteRenderer Component, bool Enabled)[] renderers, bool hidden)
    {
        foreach (var renderer in renderers)
            if (renderer.Component != null) ZhugeVisuals.SetEnabled(renderer.Component, !hidden && renderer.Enabled);
    }

    private static void UnloadBarrel()
    {
        int index = Barrels.Count - 1;
        if (index < 0) { ResetJob(); return; }
        float catapultX = _catapult.transform.position.x;
        float tolerance = Barrels[index].Barrel.targetCatapultDistance;
        float x = ClampGround(ZhugeLiumaPolicy.BarrelDropX(catapultX, _side, tolerance));
        // Native Update takes ownership on this drop. A terrain edge can preclude the receiving position.
        RollableOilBarrel barrel = Barrels[index].Barrel;
        ReleaseBarrel(index, x, _snap.GroundTopY);
        if (MathF.Abs(x - catapultX) >= tolerance) RestoreBarrelWork(barrel, _kingdom);
        _nextUnload = _clock + ZhugeLiumaPolicy.BarrelUnloadInterval;
        if (Barrels.Count == 0) ResetJob();
    }

    private static void ReleaseBarrel(int index, float x, float groundY)
    {
        var cargo = Barrels[index];
        var barrel = cargo.Barrel;
        if (barrel != null)
        {
            MoveCargo(barrel, cargo.Body, x, groundY + 0.5f);
            foreach (var collider in cargo.Colliders)
                if (collider.Component != null) collider.Component.enabled = collider.Enabled;
            if (cargo.Body != null) cargo.Body.simulated = cargo.Simulated;
            SetBarrelRenderers(cargo.Renderers, hidden: false);
            barrel._delivered = false;
            // OnEnable adds the work order. Keep the pickup guard up through its synchronous reassign.
            barrel.enabled = cargo.Enabled;
        }
        Barrels.RemoveAt(index);
    }

    private static void RestoreBarrelWork(RollableOilBarrel barrel, Kingdom kingdom)
    {
        if (kingdom == null || !InLayer(barrel) || !NetworkBigBoss.HasWorldAuth) return;
        if (kingdom.CheckWork(barrel)) kingdom.ReassignWork();
        else kingdom.AddWork(barrel);
    }

    private static DroppableTool FindTool()
    {
        DroppableTool best = null;
        float nearest = float.PositiveInfinity;
        var drops = Managers.Inst?.dropManager?._droppedItemList;
        if (drops != null)
        {
            for (int i = 0; i < drops.Count; i++)
            {
                var drop = drops[i];
                if (drop != null) Consider(drop.TryCast<DroppableTool>());
            }
        }
        else
        {
            foreach (DroppableTool tool in EnabledTools.Values) Consider(tool);
        }
        return best;

        void Consider(DroppableTool tool)
        {
            if (!ToolAvailable(tool)) return;
            float x = tool.transform.position.x;
            float distance = MathF.Abs(x - _x);
            if (distance < nearest && !RouteThreatened(x))
            {
                nearest = distance;
                best = tool;
            }
        }
    }

    private static bool ToolAvailable(DroppableTool tool)
    {
        if (!InLayer(tool) || FarmSpecialistCitizen.IsSpecialistTool(tool)
            || tool.pickedUp || tool.IsFake() || tool.parentShopRef != null
            || tool.friendlyClaimer != null || tool.enemyClaimer != null
            || tool.pickUpPolicy is PickUpPolicy.Nobody or PickUpPolicy.OnlyClaimer or PickUpPolicy.Blocked) return false;
#if KTC_GAME_248 || KTC_GAME_250
        if (tool.CompareTag("Javelin")) return false;
#endif
        // A tool already in the final TTL fade dims its SpriteRenderer alpha below 1.
        var renderer = tool.GetComponent<SpriteRenderer>();
        if (tool.selfDestruct && renderer != null && renderer.color.a < 0.99f) return false;
        float x = tool.transform.position.x;
        return ZhugeLiumaPolicy.IsFrontierTool(x, _snap.CampfireX, WallX(ZhugeLiumaPolicy.SideOf(x, _snap.CampfireX)))
            && !CustomShopStocks.Musket.Holds(tool) && !CustomShopStocks.Shield.Holds(tool)
            && !MusketeerShop.IsRackGun(tool) && !HeavyShieldShopShell.IsStockParked(tool);
    }

    private static void LoadTool(DroppableTool tool)
    {
        float originalZ = tool.transform.position.z;
        if (!float.IsFinite(originalZ))
            originalZ = ZhugeDepthContract.ResolveMuNiuToolDropDepth(_layer != null ? _layer.position.z : 0f);
        var cargo = new ToolCargo
        {
            Tool = tool, InstanceId = tool.GetInstanceID(), Friendly = tool.pickUpPolicy, Enemy = tool.CurrentEnemyPolicy,
            OriginalZ = originalZ,
            Collider = tool._collider, PhysicalCollider = tool._physicalCollider, Body = tool._rigidbody,
        };
        cargo.ColliderEnabled = cargo.Collider != null && cargo.Collider.enabled;
        cargo.PhysicalColliderEnabled = cargo.PhysicalCollider != null && cargo.PhysicalCollider.enabled;
        cargo.Simulated = ReadBodySimulated(cargo.Body);
        _tool = cargo;
        tool.pickUpPolicy = PickUpPolicy.Blocked;
        tool.CurrentEnemyPolicy = PickUpPolicy.Blocked;
        if (cargo.Collider != null) cargo.Collider.enabled = false;
        if (cargo.PhysicalCollider != null) cargo.PhysicalCollider.enabled = false;
        SuspendBody(cargo.Body);
    }

    private static void ReleaseTool(float x, float groundY)
    {
        ToolCargo cargo = _tool;
        if (cargo == null) return;
        var tool = cargo.Tool;
        if (IsCarriedTool(tool))
        {
            MoveCargo(tool, cargo.Body, x, groundY + 0.25f, cargo.OriginalZ);
            if (cargo.Collider != null) cargo.Collider.enabled = cargo.ColliderEnabled;
            if (cargo.PhysicalCollider != null) cargo.PhysicalCollider.enabled = cargo.PhysicalColliderEnabled;
            if (cargo.Body != null) cargo.Body.simulated = cargo.Simulated;
            tool.CurrentEnemyPolicy = cargo.Enemy;
            tool.pickUpPolicy = cargo.Friendly;
        }
        _tool = null;
    }

    private static float? FindToolDropX()
    {
        // Test both resident strips against live structures. These registries are only read during a delivery.
        Span<float> positions = stackalloc float[14];
        for (int i = 0; i < positions.Length; i++)
            positions[i] = _snap.CampfireX + (i < 7 ? _side : -_side) * (4f + (i % 7) * 0.5f);
        for (int i = 0; i < positions.Length; i++)
        {
            float x = positions[i];
            if (x <= _snap.GroundMinX + 0.25f || x >= _snap.GroundMaxX - 0.25f
                || (_leftWallX.HasValue && x <= _leftWallX.Value + 1f) || (_rightWallX.HasValue && x >= _rightWallX.Value - 1f))
                positions[i] = float.NaN;
        }
        for (int order = -1; ; order--)
        {
            Wall left = _kingdom.GetWall(Side.Left, order), right = _kingdom.GetWall(Side.Right, order);
            if (left == null && right == null) break;
            ExcludeNear(positions, left, 1f);
            ExcludeNear(positions, right, 1f);
        }
        var portals = _kingdom.AllPortals;
        if (portals != null)
            foreach (var portal in portals) ExcludeNear(positions, portal, 2f);

        var payables = Managers.Inst?.payables;
        var all = payables != null ? payables.AllPayables : null;
        for (int i = 0; all != null && i < payables.currentPayableCount && i < all.Length; i++)
        {
            var payable = all[i];
            if (InLayer(payable) && MathF.Abs(payable.transform.position.x - _snap.CampfireX) <= 9f
                && payable.TryCast<PayableShop>() != null) ExcludeNear(positions, payable, 1.6f);
        }
        foreach (float x in positions)
            if (float.IsFinite(x)) return x;
        return null;
    }

    private static void ExcludeNear(Span<float> positions, Component obstacle, float clearance)
    {
        if (!InLayer(obstacle)) return;
        float x = obstacle.transform.position.x;
        for (int i = 0; i < positions.Length; i++)
            if (MathF.Abs(positions[i] - x) < clearance) positions[i] = float.NaN;
    }

    internal static void ReadThreats(Transform layer, List<float> positions)
    {
        positions.Clear();
        var enemies = Managers.Inst?.enemies?._enemies;
        if (enemies == null) return;
        foreach (Enemy enemy in enemies)
        {
            if (enemy == null || !enemy.gameObject.activeInHierarchy || !enemy.transform.IsChildOf(layer)
                || !enemy.IsThreat || enemy.IsDespawning || (enemy.damageable != null && enemy.damageable.isDead)) continue;
            positions.Add(enemy.transform.position.x);
        }
    }

    private static bool RouteThreatened(float destination) => RouteThreatened(_x, destination);

    private static bool RouteThreatened(float from, float destination)
    {
        foreach (float enemyX in Threats)
            if (ZhugeLiumaPolicy.ThreatOnRoute(from, destination, enemyX)) return true;
        return false;
    }

    private static float? WallX(int side) => side < 0 ? _leftWallX : _rightWallX;

    private static float? FindIntactWallX(Kingdom kingdom, Side side)
    {
        for (int order = -1; ; order--)
        {
            Wall wall = kingdom.GetWall(side, order);
            if (wall == null) return null;
            if (InLayer(wall) && wall.isIntact) return wall.transform.position.x;
        }
    }

    private static int WagonCount => _job switch
    {
        ZhugeLiumaJob.Barrels => Barrels.Count,
        ZhugeLiumaJob.Tool => _tool != null ? 1 : 0,
        ZhugeLiumaJob.Materials => 1,
        _ => 0,
    };

    private static void Render()
    {
        if (_head == null)
        {
            _root = new GameObject("KEM_ZhugeLiuma");
            _root.transform.SetParent(_layer, false);
            _referenceRenderer = ZhugeVisuals.FindReferenceRenderer(_layer);
            _head = _root.AddComponent<SpriteRenderer>();
            ZhugeVisuals.ApplyAppearance(_head, _referenceRenderer, 0);
            _head.sortingOrder = 0;
        }
        int cycle = _moving ? (int)(_clock * 9f) % 8 : 0;
        int headFrame = _turnRemaining > TurnDuration * 0.45f ? 6 : _turnRemaining > 0f ? 7
            : _moving ? cycle % 4 : _clock < _brakeUntil ? 5 : 4;
        float layerZ = _layer != null ? _layer.position.z : 0f;
        Pose(_head, headFrame, _x, _snap.GroundTopY, ZhugeDepthContract.ResolveLiumaHeadDepth(layerZ), _facingRight);
        int count = WagonCount;
#if BIE || (ANDROID && IL2CPP)
        _lastHeadFrame = (byte)headFrame;
        _lastWagonCount = (byte)count;
#endif
        for (int i = 0; i < Wagons.Length; i++)
        {
            var wagon = Wagons[i];
            if (i >= count)
            {
#if BIE || (ANDROID && IL2CPP)
                LastWagonFrames[i] = 0;
#endif
                if (wagon != null && wagon.enabled) ZhugeVisuals.SetEnabled(wagon, false);
                continue;
            }
            if (wagon == null)
            {
                var child = new GameObject("Wagon");
                child.transform.SetParent(_root.transform, false);
                wagon = Wagons[i] = child.AddComponent<SpriteRenderer>();
                ZhugeVisuals.ApplyAppearance(wagon, _referenceRenderer, 0);
                wagon.sortingOrder = 0;
            }
            int frame = _stage == Stage.UnloadingMaterials ? _materialUnload.Frame
                : ZhugeLiumaPolicy.WagonFrame(_job, cycle, _stage != Stage.ToDepot
                    && !(_stage == Stage.Retreating && _resumeStage == Stage.ToDepot) && !_materialUnload.Finished, _moving);
            float x = ZhugeLiumaPolicy.WagonX(_x, _facingRight, i);
            float wagonZ = ZhugeDepthContract.ResolveLiumaWagonDepth(layerZ, i);
#if BIE || (ANDROID && IL2CPP)
            LastWagonFrames[i] = (byte)frame;
#endif
            Pose(wagon, frame, x, _snap.GroundTopY, wagonZ, _facingRight);
            if (_job == ZhugeLiumaJob.Barrels)
            {
                var cargo = Barrels[i];
                if (cargo.Barrel != null) MoveCargo(cargo.Barrel, cargo.Body, x, _snap.GroundTopY + 0.45f);
            }
            else if (_tool != null && IsCarriedTool(_tool.Tool))
                MoveCargo(_tool.Tool, _tool.Body, x, _snap.GroundTopY + 0.35f,
                    ZhugeDepthContract.ResolveLiumaCarriedToolDepth(wagonZ));
        }
    }

    private static void Pose(SpriteRenderer renderer, int frame, float x, float groundY, float z, bool facingRight)
    {
        var sprite = ZhugeVisuals.Liuma(frame);
        if (renderer.sprite != sprite) renderer.sprite = sprite;
        ZhugeVisuals.SetEnabled(renderer, sprite != null);
        ZhugeVisuals.SetFlipX(renderer, !facingRight);
        ZhugeVisuals.SetPosition(renderer.transform, new Vector3(x, groundY, z));
    }

#if BIE || (ANDROID && IL2CPP)
    internal static ZhugeSync.LiumaSnapshot CaptureHostState(bool paused)
    {
        if (_root == null) return default;
        Span<short> barrels = stackalloc short[ZhugeSync.MaxLiumaBarrels];
        barrels.Clear();
        byte barrelCount = 0;
        foreach (var cargo in Barrels)
        {
            if (barrelCount >= ZhugeSync.MaxLiumaBarrels) break;
            if (!InLayer(cargo.Barrel)) continue;
            short id = FarmSpecialistCitizen.TryGetDynamicNetId(cargo.Barrel.gameObject);
            if (id > 0) barrels[barrelCount++] = id;
        }
        short toolId = _tool != null && InLayer(_tool.Tool)
            ? FarmSpecialistCitizen.TryGetDynamicNetId(_tool.Tool.gameObject) : (short)0;
        byte flags = (byte)(1 | (_facingRight ? 2 : 0) | (paused ? 4 : 0));
        return new(flags, _lastHeadFrame, _lastWagonCount, LastWagonFrames[0], LastWagonFrames[1], LastWagonFrames[2],
            LastWagonFrames[3], LastWagonFrames[4], LastWagonFrames[5], _x, _snap.GroundTopY, barrelCount,
            barrels[0], barrels[1], barrels[2], barrels[3], barrels[4], barrels[5], toolId);
    }

    internal static void TickClient(Transform layer, SpriteRenderer reference, ZhugeSync.LiumaSnapshot state, float dt, bool playing)
    {
        if (_clientLayer != layer || !state.Present) ClearClient();
        if (!state.Present) return;

        _clientLayer = layer;
        if (_clientHead == null)
        {
            _clientHead = CreateClientRenderer("KEM_ZhugeLiuma", layer, reference);
            _clientX = state.X;
        }
        else if (MathF.Abs(_clientX - state.X) > 2.25f) _clientX = state.X;
        else if (playing && !state.Paused && dt > 0f) _clientX = Mathf.Lerp(_clientX, state.X, Mathf.Min(1f, 14f * dt));

        float layerZ = layer.position.z;
        Pose(_clientHead, state.HeadFrame, _clientX, state.GroundY, ZhugeDepthContract.ResolveLiumaHeadDepth(layerZ), state.FacingRight);
        for (int i = 0; i < ClientWagons.Length; i++)
        {
            var wagon = ClientWagons[i];
            if (i >= state.WagonCount)
            {
                if (wagon != null) ZhugeVisuals.SetEnabled(wagon, false);
                continue;
            }
            if (wagon == null) ClientWagons[i] = wagon = CreateClientRenderer("Wagon", _clientHead.transform, reference);
            Pose(wagon, state.WagonFrame(i), ZhugeLiumaPolicy.WagonX(_clientX, state.FacingRight, i),
                state.GroundY, ZhugeDepthContract.ResolveLiumaWagonDepth(layerZ, i), state.FacingRight);
        }

        SyncClientBarrels(state, layer);
        short toolId = state.WagonCount > 0 ? state.CarriedToolNetId : (short)0;
        var tool = FarmSpecialistCitizen.TryFindDynamicObject(toolId, layer, out var go) ? go.GetComponent<DroppableTool>() : null;
        if (tool != null && (!tool.isActiveAndEnabled || tool.pickedUp)) tool = null;
        if (_clientTool != null && (tool == null || _clientTool.Tool != tool || _clientToolNetId != toolId)) RestoreClientTool();
        if (tool == null) return;
        if (_clientTool == null)
        {
            var body = tool._rigidbody;
            _clientTool = new ToolCargo
            {
                Tool = tool, Body = body, Simulated = ReadBodySimulated(body, clientTool: true),
                OriginalZ = tool.transform.position.z,
            };
            _clientToolNetId = toolId;
            SuspendBody(body);
        }
        MoveCargo(tool, _clientTool.Body, ZhugeLiumaPolicy.WagonX(_clientX, state.FacingRight, 0),
            state.GroundY + 0.35f, ZhugeDepthContract.ResolveLiumaCarriedToolDepth(ZhugeDepthContract.ResolveLiumaWagonDepth(layerZ, 0)));
    }

    private static SpriteRenderer CreateClientRenderer(string name, Transform parent, SpriteRenderer reference)
    {
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        var renderer = root.AddComponent<SpriteRenderer>();
        ZhugeVisuals.ApplyAppearance(renderer, reference, 0);
        renderer.sortingOrder = 0;
        return renderer;
    }

    private static void SyncClientBarrels(ZhugeSync.LiumaSnapshot state, Transform layer)
    {
        for (int i = ClientBarrels.Count - 1; i >= 0; i--)
        {
            var cargo = ClientBarrels[i];
            if (state.ContainsBarrel(cargo.NetId)
                && cargo.Native != null && FarmSpecialistCitizen.TryFindDynamicObject(cargo.NetId, layer, out var go)
                && go == cargo.Native.gameObject) continue;
            RestoreClientBarrel(cargo);
            ClientBarrels.RemoveAt(i);
        }

        for (int i = 0; i < state.BarrelCount; i++)
        {
            short netId = state.BarrelNetId(i);
            ClientBarrel cargo = null;
            foreach (var tracked in ClientBarrels)
                if (tracked.NetId == netId) { cargo = tracked; break; }
            if (cargo == null)
            {
                if (!FarmSpecialistCitizen.TryFindDynamicObject(netId, layer, out var go)) continue;
                var barrel = go.GetComponent<RollableOilBarrel>();
                if (barrel == null) continue;
                var body = barrel._rigidbody;
                cargo = new ClientBarrel
                {
                    NetId = netId, Native = barrel, Body = body, Simulated = ReadBodySimulated(body),
                    Renderers = CaptureRenderers(barrel),
                };
                ClientBarrels.Add(cargo);
                SuspendBody(body);
            }
            SetBarrelRenderers(cargo.Renderers, hidden: true);
        }
    }

    private static void RestoreClientBarrel(ClientBarrel cargo)
    {
        SetBarrelRenderers(cargo.Renderers, hidden: false);
        if (cargo.Body != null) cargo.Body.simulated = cargo.Simulated;
    }

    private static void RestoreClientTool()
    {
        var cargo = _clientTool;
        _clientTool = null;
        _clientToolNetId = 0;
        if (cargo == null) return;
        if (cargo.Tool != null)
        {
            var transform = cargo.Tool.transform;
            var position = transform.position;
            position.z = cargo.OriginalZ;
            ZhugeVisuals.SetPosition(transform, position);
        }
        if (cargo.Body != null) cargo.Body.simulated = cargo.Simulated;
    }

    internal static void ClearClient()
    {
        RestoreClientTool();
        foreach (var cargo in ClientBarrels) RestoreClientBarrel(cargo);
        ClientBarrels.Clear();
        if (_clientHead != null)
        {
            _clientHead.gameObject.SetActive(false);
            Object.Destroy(_clientHead.gameObject);
        }
        _clientHead = null;
        _clientLayer = null;
        Array.Clear(ClientWagons, 0, ClientWagons.Length);
    }
#endif

    private static bool ReadBodySimulated(Rigidbody2D body, bool clientTool = false)
    {
#if ANDROID
        // Android libunity.so strips Rigidbody2D::get_simulated while keeping set_simulated;
        // native remote tools start kinematic with simulation disabled. A native drop restores dynamic physics.
        return body != null && (!clientTool || body.bodyType == RigidbodyType2D.Dynamic);
#else
        return body != null && body.simulated;
#endif
    }

    private static void SuspendBody(Rigidbody2D body)
    {
        if (body == null) return;
        body.velocity = Vector2.zero;
        body.angularVelocity = 0f;
        body.simulated = false;
    }

    private static void MoveCargo(Component component, Rigidbody2D body, float x, float y, float? targetZ = null)
    {
        var transform = component.transform;
        float z = targetZ is float depth && float.IsFinite(depth) ? depth : transform.position.z;
        ZhugeVisuals.SetPosition(transform, new Vector3(x, y, z));
        if (body != null) body.position = new Vector2(x, y);
    }

    private static bool InLayer(Component component)
        => component != null && component.gameObject.activeInHierarchy && component.transform.IsChildOf(_layer);

    private static bool ValidGround(in ZhugeWorldTimeSnapshot snap)
        => float.IsFinite(snap.CampfireX) && float.IsFinite(snap.GroundTopY) && float.IsFinite(snap.LayerZ)
            && float.IsFinite(snap.GroundMinX) && float.IsFinite(snap.GroundMaxX) && snap.GroundMinX < snap.GroundMaxX;

    private static float ClampGround(float x) => ClampGround(x, _snap.GroundMinX, _snap.GroundMaxX);

    private static float ClampGround(float x, float minX, float maxX)
    {
        float inset = MathF.Min(0.25f, (maxX - minX) * 0.5f);
        return Math.Clamp(x, minX + inset, maxX - inset);
    }

    internal static void FlushAllCargoToGroundForSave(Transform layer, Kingdom kingdom, float minX, float maxX)
    {
        if (_layer == null || layer != _layer || kingdom != _kingdom) return;
        if (!float.IsFinite(minX) || !float.IsFinite(maxX) || minX >= maxX)
        {
            minX = _snap.GroundMinX;
            maxX = _snap.GroundMaxX;
        }
        bool hadBarrels = Barrels.Count > 0;
        for (int i = Barrels.Count - 1; i >= 0; i--)
            ReleaseBarrel(i, ClampGround(ZhugeLiumaPolicy.WagonX(_x, _facingRight, i), minX, maxX), _snap.GroundTopY);
        ReleaseTool(ClampGround(ZhugeLiumaPolicy.WagonX(_x, _facingRight, 0), minX, maxX), _snap.GroundTopY);
        if (hadBarrels && kingdom != null && NetworkBigBoss.HasWorldAuth) kingdom.ReassignWork();
        ResetJob();
    }

    private static void ResetJob()
    {
        _job = ZhugeLiumaJob.None;
        _stage = _resumeStage = Stage.Idle;
        _pickupBarrel = null;
        _catapult = null;
        _pickupTool = null;
        _building = null;
        _construction = null;
        _toolDropX = null;
        _materialUnload = default;
        Pickups.Clear();
    }

    internal static void Clear(string reason, bool flushOnDisable = false)
    {
        bool flushIfLive = flushOnDisable || reason == "context-inactive" || reason == "world-changed";
        if ((Barrels.Count != 0 || _tool != null) && flushIfLive
            && _layer != null && _layer.gameObject.activeInHierarchy && _kingdom != null
            && Managers.Inst?.kingdom == _kingdom && Managers.Inst?.world?.gameLayer == _layer
            && NetworkBigBoss.HasWorldAuth)
        {
            FlushAllCargoToGroundForSave(_layer, _kingdom, _snap.GroundMinX, _snap.GroundMaxX);
        }
        else
        {
            Barrels.Clear();
            _tool = null;
        }
        ResetJob();
        if (_root != null) Object.Destroy(_root);
        _root = null;
        _head = null;
        _referenceRenderer = null;
        _kingdom = null;
        _layer = null;
        _clock = _nextScan = _nextThreatScan = _nextUnload = _turnRemaining = _brakeUntil = 0f;
        _leftWallX = _rightWallX = null;
        _moving = false;
        Array.Clear(Wagons, 0, Wagons.Length);
#if BIE || (ANDROID && IL2CPP)
        _lastHeadFrame = _lastWagonCount = 0;
        Array.Clear(LastWagonFrames, 0, LastWagonFrames.Length);
#endif
        Threats.Clear();
        BarrelCandidates.Clear();
    }
}
#endif
