#if !ZHUGE_CORE_ONLY
using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;
#if ANDROID
using Il2Cpp;
#endif

namespace KingdomEnhancedMod;

internal static class ZhugeMuNiuRuntime
{
    private const float FarmScanInterval = 0.8f;
    private const float ThreatScanInterval = 0.18f;
    private const float ThreatRange = 6f;
    private const float DustInterval = 0.09f;
    private const float DustGravity = -4.2f;
    private const float FarmMatchDistance = 0.25f;
    private const float ActorMatchDistance = 1.25f;
    private const float ToolMatchDistance = 1f;
    private const FarmSpecialistKind Kind = FarmSpecialistKind.MuNiu;

    private struct DustGrain
    {
        internal SpriteRenderer Renderer;
        internal Transform Transform;
        internal Vector3 Position;
        internal Vector2 Velocity;
        internal Color Tint;
        internal float Lifetime;
        internal float Remaining;
    }

    private sealed class Crew
    {
        internal Farmhouse Farm;
        internal Farmland Field;
        internal Farmer Citizen;
        internal ZhugeMuNiuBehavior Behavior;
        internal readonly DustGrain[] Dust = new DustGrain[6];
        internal float DustCooldown;
        internal ZhugeMuNiuLeisureState Leisure;
        internal bool AtLeisure;
        internal float FarmX, RestX, RestCenterX;
#if BIE || (ANDROID && IL2CPP)
        internal int LastFrame = -1;
        internal bool LastFacingRight, LastEmitsDust;
        internal float LastX, LastY;
#endif
        internal float X => Behavior.X;
    }

    private static readonly Dictionary<int, Crew> Crews = new();
    private static readonly List<int> Removed = new();
    private static readonly List<float> Threats = new();
    private static readonly List<float> SameSideXs = new();
    private static readonly System.Random DustRandom = new();
    private static Kingdom _kingdom;
    private static Transform _layer;
    private static float _clock, _nextScan, _nextThreatScan;
    private static int _land = -1, _pendingRebindLand = -1;
    private static ZhugeCampaignRecord _record;
    private static SpriteRenderer _reference;
    private static float? _townLeftX, _townRightX;
    private static bool _reassignNeeded;

    internal static void Install()
        => FarmSpecialistCitizen.RegisterCallbacks(Kind, OnCitizenPromoted, OnCitizenReleased, OnToolEnded,
            HasFreeEligibleFarmhouse);

    private static bool HasFreeEligibleFarmhouse()
    {
        if (_layer == null || _kingdom == null || !ZhugeRuntime.IsMuNiuActive) return false;
        var farms = _kingdom.GetFarmHouses();
        if (farms == null) return false;
        foreach (var farm in farms)
            if (FarmAvailable(farm, _layer) && !Crews.ContainsKey(farm.GetInstanceID()))
                return true;
        return false;
    }

    internal static bool HasMuNiuOnFarm(Farmhouse farm)
    {
        if (farm == null) return false;
#if BIE || (ANDROID && IL2CPP)
        if (ZhugeNetwork.IsOnlineClient)
        {
            if (!ZhugeNetwork.ClientActive || _clientLayer == null || !farm.gameObject.activeInHierarchy
                || !farm.transform.IsChildOf(_clientLayer)) return false;
            float farmX = farm.transform.position.x;
            foreach (var op in _clientOperators)
                if (MathF.Abs(op.FarmX - farmX) <= FarmMatchDistance) return true;
            return false;
        }
#endif
        if (!ZhugeRuntime.IsMuNiuActive) return false;
        var managers = Managers.Inst;
        var layer = managers?.world?.gameLayer;
        if (layer == null || !farm.transform.IsChildOf(layer) || !farm.gameObject.activeInHierarchy) return false;
        if (layer == _layer && managers.kingdom == _kingdom
            && Crews.TryGetValue(farm.GetInstanceID(), out var crew) && IsLiveOperator(crew, layer)) return true;

        // Native farmhouse limits may be queried while the island is still loading.
        if (!ZhugePersistence.TryGetCurrentLiveRecord(out var record, out int land, out _)
            || !record.IsWorkshopUnlocked(land) || managers.game?.currentLand != land) return false;
        bool observed = layer == _layer && _land == land && ReferenceEquals(_record, record);
        if (observed && _pendingRebindLand != _land) return false;
        float x = farm.transform.position.x;
        return record.MuNiuOperators?.Exists(saved => saved != null && saved.Land == land
            && MathF.Abs(saved.FarmX - x) <= FarmMatchDistance) == true;
    }

    internal static int ModifyMaxFarmlands(Farmhouse farm, int nativeMax)
        => HasMuNiuOnFarm(farm) ? ZhugeMuNiuPolicy.MaxFarmlands(farm.level, farm.maxFarmlands, nativeMax, true) : nativeMax;

    internal static bool CanPurchaseMuNiu(Kingdom kingdom, Transform layer, bool unlocked)
        => ZhugeMuNiuPolicy.CanPurchaseMuNiu(unlocked, CountLiveOperators(layer),
            FarmSpecialistCitizen.CountTools(Kind, layer), CountEligibleFarmhouses(kingdom, layer));

    private static int CountLiveOperators(Transform layer)
    {
        int count = 0;
        foreach (var crew in Crews.Values)
            if (IsLiveOperator(crew, layer)) count++;
        return count;
    }

    private static int CountEligibleFarmhouses(Kingdom kingdom, Transform layer)
    {
        int count = 0;
        var farms = kingdom?.GetFarmHouses();
        if (farms != null)
            foreach (var farm in farms)
                if (FarmAvailable(farm, layer)) count++;
        return count;
    }

    internal static bool TrySpawnToolAtPavilion(Transform layer, GameObject dropper, float pavilionX, float groundY, float layerZ)
    {
        if (layer == null || layer != _layer || dropper == null) return false;
        var sprite = ZhugeVisuals.MuNiuTool();
        if (sprite == null) return false;
        float offset = ZhugeAtlasContract.PavilionMuNiuGroundPickupFrontOffsetX;
        var xs = new List<float>();
        FarmSpecialistCitizen.CollectToolXs(Kind, layer, xs);
        if (xs.Exists(x => MathF.Abs(x - pavilionX - offset) < 0.45f))
            offset = ZhugeAtlasContract.PavilionMuNiuGroundPickupSideOffsetX;
        float toolZ = ZhugeDepthContract.ResolveMuNiuToolDropDepth(layerZ);
        var position = new Vector3(pavilionX + offset, groundY + 0.25f, toolZ);
        return FarmSpecialistCitizen.SpawnTool(layer, dropper, Kind, position, Vector2.zero, sprite) != null;
    }

    internal static void SaveIslandSnapshot(ZhugeCampaignRecord record, int land)
    {
        if (record == null || !ReferenceEquals(record, _record) || land != _land || _pendingRebindLand == land) return;
        var actors = new List<(float FarmX, float ActorX)>();
        foreach (var crew in Crews.Values)
            if (FarmAvailable(crew.Farm, _layer) && IsLiveOperator(crew, _layer))
                actors.Add((crew.Farm.transform.position.x, crew.Citizen.transform.position.x));
        var tools = new List<float>();
        FarmSpecialistCitizen.CollectToolXs(Kind, _layer, tools);
        record.SetMuNiuIslandSnapshot(land, actors, tools);
    }

    internal static void OnFarmlandBecomeChild(Farmland farmland, Kingdom kingdom, bool featureActive)
    {
        if (!featureActive || farmland == null || kingdom == null || kingdom != _kingdom
            || Managers.Inst?.world?.IsWinter != false) return;
        var farm = farmland.farmhouse;
        if (farm != null && Crews.TryGetValue(farm.GetInstanceID(), out var crew) && ReserveField(crew, FarmerStatueActive()))
            kingdom.ReassignFarms();
    }

    internal static bool IsMuNiuFarmland(Farmland farmland)
    {
        if (Crews.Count == 0 || farmland == null || !farmland.farmable) return false;
        Farmhouse farm = farmland.farmhouse;
        return farm != null && Crews.TryGetValue(farm.GetInstanceID(), out Crew crew)
            && crew.Farm == farm && crew.Field == farmland;
    }

    internal static void OnPreReassignFarms(Kingdom kingdom, List<Farmland> tempRemoved)
    {
        if (kingdom == null || kingdom != _kingdom || kingdom.Farmlands == null || tempRemoved == null) return;
        foreach (Crew crew in Crews.Values)
        {
            Farmland field = crew.Field;
            if (FieldBelongsTo(field, crew.Farm) && kingdom.Farmlands.Remove(field)) tempRemoved.Add(field);
        }
    }

    internal static void OnPostReassignFarms(Kingdom kingdom, List<Farmland> tempRemoved)
    {
        if (kingdom == null || kingdom.Farmlands == null || tempRemoved == null) return;
        foreach (Farmland field in tempRemoved)
        {
            if (field != null && field.farmable && field.farmhouse != null && field.gameObject.activeInHierarchy)
                kingdom.Farmlands.Add(field);
        }
        tempRemoved.Clear();
    }

    internal static Farmland FilterClosestFarmland(Kingdom kingdom, float testX, Farmland vanillaResult)
    {
        if (kingdom == null || kingdom != _kingdom || !IsMuNiuFarmland(vanillaResult)) return vanillaResult;
        Farmland best = null;
        float nearest = float.PositiveInfinity;
        foreach (Farmland farmland in kingdom.Farmlands)
        {
            if (farmland == null || !ZhugeMuNiuPolicy.CanUseOrdinaryField(farmland.farmable, IsMuNiuFarmland(farmland))) continue;
            float distance = MathF.Abs(farmland.transform.position.x - testX);
            if (distance < nearest)
            {
                best = farmland;
                nearest = distance;
            }
        }
        return best;
    }

    internal static int OnBeforeReceiveFarming(Farmland farmland)
        => IsMuNiuFarmland(farmland) && NetworkBigBoss.HasWorldAuth
            ? farmland.currentFarmPoints : -1;

    internal static void OnAfterReceiveFarming(Farmland farmland, int prevPoints)
    {
        if (prevPoints < 0 || !IsMuNiuFarmland(farmland) || !NetworkBigBoss.HasWorldAuth
            || farmland.backgroundRenderer == null) return;
        int count = ZhugeMuNiuPolicy.BonusCoins(prevPoints, farmland.currentFarmPoints, farmland.farmPoints, false);
        if (count == 0) return;
        count = ZhugeMuNiuPolicy.BonusCoins(prevPoints, farmland.currentFarmPoints, farmland.farmPoints,
            UnityEngine.Random.Range(0, 2) == 1);
        var dropper = farmland.backgroundRenderer.gameObject;
        for (int i = 0; i < count; i++)
        {
            Vector2 force = new(UnityEngine.Random.Range(-farmland.coinDropForce.x, farmland.coinDropForce.x), farmland.coinDropForce.y);
            Vector2 offset = new(UnityEngine.Random.Range(-1f, 1f), 0.875f);
            Vector3 position = farmland.transform.position + new Vector3(offset.x, offset.y, 0f);
            var coin = CurrencyManagerExt.SpawnCurrency(farmland.yieldCurrencyType, position, Quaternion.identity, null);
            if (coin != null) coin.Drop(dropper, force, offset, PickUpPolicy.Nobody);
        }
        if (Crews.TryGetValue(farmland.farmhouse.GetInstanceID(), out Crew crew) && crew.Field == farmland)
            crew.Behavior.MarkHarvest();
    }

    internal static void Tick(in ZhugeWorldTimeSnapshot snap, Transform layer, Kingdom kingdom, ZhugeCampaignRecord record)
    {
        if (record == null || !snap.InPlayableWorld || !snap.HasWorldAuth
            || kingdom == null || layer == null || !layer.gameObject.activeInHierarchy) return;
        ObserveWorld(layer, kingdom, record, snap.CurrentLand);
        if (!record.IsWorkshopUnlocked(_land) || snap.IsSaving || !snap.IsPlaying
            || !float.IsFinite(snap.DeltaTime) || snap.DeltaTime <= 0f) return;
        if (_pendingRebindLand == _land) RestoreIslandSnapshot();

        float dt = MathF.Min(snap.DeltaTime, 0.1f);
        _clock += dt;
        bool scan = _clock >= _nextScan;
        bool statue = scan && FarmerStatueActive();
        if (scan)
        {
            _nextScan = _clock + FarmScanInterval;
            _townLeftX = ZhugeRuntime.FindTownWallX(kingdom, layer, Side.Left);
            _townRightX = ZhugeRuntime.FindTownWallX(kingdom, layer, Side.Right);
        }
        if (Crews.Count > 0 && _clock >= _nextThreatScan)
        {
            _nextThreatScan = _clock + ThreatScanInterval;
            ZhugeLiumaRuntime.ReadThreats(layer, Threats);
        }

        foreach (var pair in Crews)
        {
            var crew = pair.Value;
            if (!FarmAvailable(crew.Farm, layer) || !IsLiveOperator(crew, layer))
            {
                Removed.Add(pair.Key);
                continue;
            }

            if (snap.IsWinter)
            {
                var field = crew.Field;
                if (ForgetField(crew))
                {
                    if (FieldBelongsTo(field, crew.Farm) && field.child == null) field.Unlink();
                    _reassignNeeded = true;
                }
            }
            else if (scan) _reassignNeeded |= ReserveField(crew, statue);
            UpdateCrew(crew, in snap, dt);
        }
        foreach (int key in Removed)
        {
            if (!Crews.TryGetValue(key, out var crew)) continue;
            if (IsLiveOperator(crew, layer) && TryRebindUpgradedFarm(key, crew)) continue;
            FarmSpecialistCitizen.UnbindCitizen(crew.Citizen, restoreNative: true);
            if (Crews.ContainsKey(key)) ReleaseCrew(key, crew);
        }
        Removed.Clear();
        if (_reassignNeeded)
        {
            _reassignNeeded = false;
            kingdom.ReassignFarms();
        }
    }

    private static void UpdateCrew(Crew crew, in ZhugeWorldTimeSnapshot snap, float dt)
    {
        var field = crew.Field;
        float farmX = crew.Farm.transform.position.x;
        float tileX = field != null ? field.transform.position.x : crew.RestX;
        float minEdge = tileX;
        float maxEdge = tileX;
        bool work = field != null && float.IsFinite(farmX) && float.IsFinite(tileX) && tileX != farmX
            && ZhugeMuNiuPolicy.CanPlow(snap.IsDaytime && !snap.IsNight, snap.IsWinter, snap.IsRedMoon,
                snap.CurrentHour, snap.DayEndHour, false);
        if (work)
        {
            SameSideXs.Clear();
            float side = tileX - farmX;
            var fields = crew.Farm.farmlands;
            for (int i = 0; fields != null && i < fields.Count; i++)
            {
                var candidate = fields[i];
                if (!FieldBelongsTo(candidate, crew.Farm)) continue;
                float x = candidate.transform.position.x;
                if (float.IsFinite(x) && (x - farmX) * side > 0f) SameSideXs.Add(x);
            }
            (minEdge, maxEdge) = ZhugeMuNiuPolicy.ComputePatrolBounds(farmX, tileX, SameSideXs);
            work = !EnemyNearbySpan(minEdge, maxEdge, crew.X);
        }

        bool knockedBack = FarmSpecialistCitizen.IsKnockedBack(crew.Citizen);
        if (knockedBack) crew.Behavior.SyncX(crew.Citizen.transform.position.x);
        float homeX = crew.RestX;
        if (!work)
        {
            bool insideWalls = _townLeftX is float left && _townRightX is float right && left < farmX && farmX < right;
            homeX = ZhugeMuNiuPolicy.HomeShelterCenter(crew.Farm.level, farmX, snap.CampfireX, insideWalls);
        }

        if (crew.AtLeisure && (work || knockedBack || crew.RestCenterX != homeX))
        {
            crew.Behavior.SyncX(crew.Citizen.transform.position.x);
            crew.Behavior.CancelWork();
            crew.AtLeisure = false;
        }
        bool cultivate = !knockedBack && !crew.AtLeisure
            && crew.Behavior.Advance(dt, work, farmX, homeX, minEdge, maxEdge);
        int frame = ZhugeMuNiuBehavior.FrameFor(in crew.Behavior, _clock);
        float targetX = crew.X;
        bool facingRight = crew.Behavior.FacingRight;
        if (!work && !knockedBack && crew.Behavior.Phase == ZhugeMuNiuPhase.RestAtHome)
        {
            if (!crew.AtLeisure)
            {
                crew.Leisure = new ZhugeMuNiuLeisureState(homeX, facingRight);
                crew.RestCenterX = homeX;
                crew.AtLeisure = true;
            }
            crew.Leisure.Advance(dt, homeX);
            (targetX, facingRight, frame) = (crew.Leisure.X, crew.Leisure.FacingRight, crew.Leisure.Frame);
        }

        float actorZ = ResolveCrewDepth(crew);
        float actualX = FarmSpecialistCitizen.UpdateCitizenPose(crew.Citizen, ZhugeVisuals.MuNiu(frame), facingRight,
            targetX, new Vector3(targetX, snap.GroundTopY, actorZ), dt);
        if (knockedBack || FarmSpecialistCitizen.IsKnockedBack(crew.Citizen))
        {
            crew.Behavior.SyncX(actualX);
            if (crew.Behavior.Phase != ZhugeMuNiuPhase.RetreatToHome) crew.Behavior.CancelWork();
            crew.AtLeisure = false;
        }
        else if (cultivate && FieldBelongsTo(field, crew.Farm)) field.ReceiveFarming();
        bool emitsDust = ZhugeMuNiuBehavior.EmitsDust(in crew.Behavior);
#if BIE || (ANDROID && IL2CPP)
        (crew.LastFrame, crew.LastFacingRight, crew.LastEmitsDust, crew.LastX, crew.LastY)
            = (frame, facingRight, emitsDust, actualX, snap.GroundTopY);
#endif
        UpdateDust(crew.Dust, ref crew.DustCooldown, crew.X, snap.GroundTopY, actorZ, crew.Behavior.FacingRight,
            emitsDust, _layer, _reference, dt);
    }

    private static float ResolveCrewDepth(Crew crew)
        => ZhugeDepthContract.ResolveMuNiuDepth(crew.Citizen != null ? crew.Citizen.transform.position.z : null,
            _layer != null ? _layer.position.z : 0f);

    private static void UpdateDust(DustGrain[] dust, ref float cooldown, float x, float groundY, float actorZ,
        bool facingRight, bool emitsDust, Transform layer, SpriteRenderer reference, float dt)
    {
        int free = -1;
        for (int i = 0; i < dust.Length; i++)
        {
            ref DustGrain grain = ref dust[i];
            if (grain.Remaining > 0f)
            {
                grain.Remaining -= dt;
                if (grain.Remaining <= 0f) ZhugeVisuals.SetEnabled(grain.Renderer, false);
                else
                {
                    grain.Position.x += grain.Velocity.x * dt;
                    grain.Position.y = MathF.Max(groundY,
                        grain.Position.y + (grain.Velocity.y + DustGravity * dt * 0.5f) * dt);
                    grain.Velocity.y += DustGravity * dt;
                    ZhugeVisuals.SetPosition(grain.Transform, grain.Position);
                    Color tint = grain.Tint;
                    tint.a *= grain.Remaining / grain.Lifetime;
                    ZhugeVisuals.SetColor(grain.Renderer, tint);
                    continue;
                }
            }
            if (free < 0) free = i;
        }

        if (!emitsDust)
        {
            cooldown = 0f;
            return;
        }
        cooldown -= dt;
        if (cooldown > 0f || free < 0) return;
        cooldown = MathF.Max(0f, cooldown + DustInterval);
        SpawnDust(ref dust[free], x, groundY, actorZ, facingRight, layer, reference);
    }

    private static void SpawnDust(ref DustGrain grain, float x, float groundY, float actorZ, bool facingRight,
        Transform layer, SpriteRenderer reference)
    {
        var sprite = ZhugeVisuals.MuNiuClod();
        if (sprite == null) return;
        if (grain.Renderer == null)
        {
            var root = new GameObject("KEM_ZhugeMuNiuClod");
            grain.Transform = root.transform;
            grain.Transform.SetParent(layer, false);
            grain.Renderer = root.AddComponent<SpriteRenderer>();
            ZhugeVisuals.ApplyAppearance(grain.Renderer, reference, 0);
            grain.Renderer.sortingOrder = 0;
        }

        float direction = facingRight ? 1f : -1f;
        float variation = (float)DustRandom.NextDouble();
        grain.Lifetime = grain.Remaining = 0.28f + 0.12f * variation;
        float clodZ = ZhugeDepthContract.ResolveMuNiuClodDepth(actorZ);
        grain.Position = new Vector3(x - direction * 0.22f, groundY + 0.02f, clodZ);
        grain.Velocity = new Vector2(-direction * (0.18f + variation * 0.32f), 0.41f + variation * 0.35f);
        grain.Tint = DustRandom.Next(3) switch
        {
            0 => new Color(0.65f, 0.44f, 0.26f, 0.9f),
            1 => new Color(0.79f, 0.60f, 0.37f, 0.9f),
            _ => new Color(0.56f, 0.55f, 0.30f, 0.9f),
        };
        grain.Renderer.sprite = sprite;
        ZhugeVisuals.SetLocalScale(grain.Transform, Vector3.one * (variation < 0.5f ? 0.5f : 1f));
        ZhugeVisuals.SetPosition(grain.Transform, grain.Position);
        ZhugeVisuals.SetColor(grain.Renderer, grain.Tint);
        ZhugeVisuals.SetEnabled(grain.Renderer, true);
    }

#if BIE || (ANDROID && IL2CPP)
    private sealed class ClientDust
    {
        internal readonly DustGrain[] Grains = new DustGrain[6];
        internal float Cooldown, X;
    }

    private static readonly Dictionary<short, ClientDust> ClientDustById = new();
    private static readonly List<short> RemovedClientDust = new(ZhugeSync.MaxMuNiuOperators);
    private static Transform _clientLayer;
    private static ZhugeSync.MuNiuOperatorState[] _clientOperators = ZhugeSync.MuNiuSnapshot.Empty.Operators;

    internal static void TryCaptureHostState(List<ZhugeSync.MuNiuOperatorState> operators, List<short> toolNetIds, bool paused)
    {
        operators.Clear();
        foreach (var crew in Crews.Values)
        {
            if (operators.Count == ZhugeSync.MaxMuNiuOperators) break;
            if (crew.LastFrame < 0 || !IsLiveOperator(crew, _layer)) continue;
            short netId = FarmSpecialistCitizen.TryGetDynamicNetId(crew.Citizen.gameObject);
            if (netId <= 0) continue;
            byte flags = (byte)((crew.LastFacingRight ? 1 : 0) | (crew.LastEmitsDust ? 2 : 0) | (paused ? 4 : 0));
            operators.Add(new(netId, flags, (byte)crew.LastFrame, crew.LastX, crew.LastY, crew.FarmX));
        }
        operators.Sort(static (left, right) => left.NetId.CompareTo(right.NetId));
        FarmSpecialistCitizen.CollectToolNetIds(Kind, _layer, toolNetIds, ZhugeSync.MaxMuNiuTools);
        toolNetIds.Sort();
    }

    internal static void TickClient(Transform layer, SpriteRenderer reference, ZhugeSync.MuNiuSnapshot state, float dt, bool playing)
    {
        if (_clientLayer != layer) ClearClient();
        _clientLayer = layer;
        _clientOperators = state.Operators;
        FarmSpecialistCitizen.SyncClientTools(Kind, state.ToolNetIds, layer, ZhugeVisuals.MuNiuTool());

        float z = ZhugeDepthContract.ResolveMuNiuDepth(null, layer.position.z);
        Span<FarmSpecialistCitizen.ClientCitizenPose> poses = stackalloc FarmSpecialistCitizen.ClientCitizenPose[state.Operators.Length];
        for (int i = 0; i < poses.Length; i++)
        {
            var op = state.Operators[i];
            poses[i] = new(op.NetId, op.Frame, op.FacingRight, op.X, op.Y, z);
            if (!ClientDustById.TryGetValue(op.NetId, out var dust))
                ClientDustById.Add(op.NetId, dust = new ClientDust { X = op.X });
            bool animate = playing && !op.Paused && dt > 0f;
            if (MathF.Abs(dust.X - op.X) > 2.25f) dust.X = op.X;
            else if (animate) dust.X = Mathf.Lerp(dust.X, op.X, Mathf.Min(1f, 14f * dt));
            if (animate)
                UpdateDust(dust.Grains, ref dust.Cooldown, dust.X, op.Y, z, op.FacingRight, op.EmitsDust, layer, reference, dt);
        }
        FarmSpecialistCitizen.SyncClientCitizens(Kind, poses, layer, reference, ZhugeVisuals.MuNiu, dt, !playing, orderOffset: 0);

        foreach (var pair in ClientDustById)
        {
            bool present = false;
            foreach (var op in state.Operators)
                if (op.NetId == pair.Key) { present = true; break; }
            if (present) continue;
            DestroyDust(pair.Value.Grains);
            RemovedClientDust.Add(pair.Key);
        }
        foreach (short netId in RemovedClientDust) ClientDustById.Remove(netId);
        RemovedClientDust.Clear();
    }

    internal static void ClearClient()
    {
        FarmSpecialistCitizen.ClearClient(Kind);
        foreach (var dust in ClientDustById.Values) DestroyDust(dust.Grains);
        ClientDustById.Clear();
        _clientOperators = ZhugeSync.MuNiuSnapshot.Empty.Operators;
        _clientLayer = null;
    }
#endif

    private static bool EnemyNearbySpan(float minX, float maxX, float crewX)
    {
        float left = MathF.Min(minX, crewX) - ThreatRange;
        float right = MathF.Max(maxX, crewX) + ThreatRange;
        foreach (float threat in Threats)
            if (threat >= left && threat <= right) return true;
        return false;
    }

    private static bool ReserveField(Crew crew, bool statueActive)
    {
        var farm = crew.Farm;
        if (!FarmAvailable(farm, _layer) || farm.farmlands == null
            || !ZhugeMuNiuPolicy.IsExpanded(farm.farmlands.Count, NativeMax(farm, statueActive)))
            return ForgetField(crew);
        var field = FindLeaf(farm);
        if (field == null) return ForgetField(crew);
        if (crew.Field == field) return false;
        float farmX = farm.transform.position.x;
        crew.RestX = farmX + (field.transform.position.x < farmX ? -1.2f : 1.2f);
        crew.Field = field;
        if (!crew.AtLeisure) crew.Behavior.CancelWork();
        return true;
    }

    private static Farmland FindLeaf(Farmhouse farm)
    {
        Farmland best = null;
        float bestX = 0f, farmX = farm.transform.position.x;
        var fields = farm.farmlands;
        for (int i = 0; fields != null && i < fields.Count; i++)
        {
            var field = fields[i];
            if (!FieldBelongsTo(field, farm) || field.child != null) continue;
            float x = field.transform.position.x;
            if (!float.IsFinite(x) || (best != null && !ZhugeMuNiuPolicy.BetterLeaf(farmX, x, bestX))) continue;
            (best, bestX) = (field, x);
        }
        return best;
    }

    private static bool FarmAvailable(Farmhouse farm, Transform layer)
        => layer != null && farm != null && farm.gameObject.activeInHierarchy && farm.transform.IsChildOf(layer)
            && ZhugeMuNiuPolicy.EligibleFarm(farm.level, farm.maxFarmlands);

    private static bool IsLiveOperator(Crew crew, Transform layer)
        => layer != null && crew.Citizen != null && crew.Citizen.isActiveAndEnabled && crew.Citizen.transform.IsChildOf(layer);

    private static bool FieldBelongsTo(Farmland field, Farmhouse farm)
        => field != null && farm != null && field.farmhouse == farm && field.farmable && field.gameObject.activeInHierarchy;

    private static int NativeMax(Farmhouse farm, bool statueActive)
        => farm.maxFarmlands + (statueActive ? farm.farmerStatueExtraFarmlands : 0);

    private static bool FarmerStatueActive()
        => CampaignSaveData.GetDeityStatus(Statue.Deity.Farmer, null) == Statue.DeityStatus.Activated;

    private static bool ForgetField(Crew crew)
    {
        bool hadField = crew.Field != null;
        crew.Field = null;
        return hadField;
    }

    private static void ObserveWorld(Transform layer, Kingdom kingdom, ZhugeCampaignRecord record, int land)
    {
        if (_layer == layer && _kingdom == kingdom && _land == land && ReferenceEquals(_record, record)) return;
        Clear("world-changed");
        (_layer, _kingdom, _record, _land) = (layer, kingdom, record, land);
        _pendingRebindLand = record.IsWorkshopUnlocked(land) ? land : -1;
        _reference = ZhugeVisuals.FindReferenceRenderer(layer);
        FarmSpecialistCitizen.SetToolSprite(Kind, ZhugeVisuals.MuNiuTool());
    }

    private static bool BindOperator(Farmer farmer, Farmhouse farm)
    {
        if (FarmSpecialistCitizen.IsSpecialist(farmer)
            || !FarmSpecialistCitizen.BindCitizen(farmer, Kind, _layer, _reference, 0)) return false;
        float farmX = farm.transform.position.x, x = farmer.transform.position.x;
        var behavior = new ZhugeMuNiuBehavior(x, farmX >= x);
        behavior.CancelWork();
        var crew = new Crew
        {
            Farm = farm, Citizen = farmer, FarmX = farmX, RestX = farmX,
            Behavior = behavior,
        };
        Crews.Add(farm.GetInstanceID(), crew);
        ReserveField(crew, FarmerStatueActive());
        return true;
    }

    private static bool TryRebindUpgradedFarm(int oldKey, Crew crew)
    {
        var farms = _kingdom.GetFarmHouses();
        if (farms == null) return false;
        foreach (var farm in farms)
        {
            if (!FarmAvailable(farm, _layer) || Crews.ContainsKey(farm.GetInstanceID())
                || MathF.Abs(farm.transform.position.x - crew.FarmX) > FarmMatchDistance) continue;
            Crews.Remove(oldKey);
            Crews.Add(farm.GetInstanceID(), crew);
            crew.Farm = farm;
            crew.FarmX = crew.RestX = farm.transform.position.x;
            crew.Field = null;
            ReserveField(crew, FarmerStatueActive());
            _reassignNeeded = true;
            return true;
        }
        return false;
    }

    private static void OnCitizenPromoted(Farmer farmer, DroppableTool tool)
    {
        if (_layer == null || _kingdom == null || !farmer.transform.IsChildOf(_layer) || !ZhugeRuntime.IsMuNiuActive) return;
        Farmhouse nearest = null;
        float x = farmer.transform.position.x, distance = float.PositiveInfinity;
        var farms = _kingdom.GetFarmHouses();
        if (farms != null)
            foreach (var farm in farms)
            {
                if (!FarmAvailable(farm, _layer) || Crews.ContainsKey(farm.GetInstanceID())) continue;
                float candidate = MathF.Abs(farm.transform.position.x - x);
                if (candidate >= distance) continue;
                (nearest, distance) = (farm, candidate);
            }
        if (nearest != null && BindOperator(farmer, nearest)) _kingdom.ReassignFarms();
    }

    private static void OnCitizenReleased(Farmer farmer)
    {
        int key = 0;
        Crew released = null;
        foreach (var pair in Crews)
        {
            if (pair.Value.Citizen != farmer) continue;
            (key, released) = (pair.Key, pair.Value);
            break;
        }
        if (released != null) ReleaseCrew(key, released);
    }

    private static void OnToolEnded(int id, bool pickedUp)
    {
        // Capacity is computed directly from tracked ground tools, which are removed before this callback.
    }

    private static void ReleaseCrew(int key, Crew crew)
    {
        Crews.Remove(key);
        DestroyDust(crew.Dust);
        if (!CanWriteFields() || !FarmAvailable(crew.Farm, _layer)) return;
        TrimExcess(crew.Farm, crew.Field);
        _reassignNeeded = true;
    }

    private static bool CanWriteFields()
    {
        var managers = Managers.Inst;
        return _kingdom != null && _layer != null && _layer.gameObject.activeInHierarchy
            && managers?.kingdom == _kingdom && managers.world?.gameLayer == _layer
            && managers.game?.currentLand == _land && !IslandSaveData.isSavingGame
            && NetworkBigBoss.HasWorldAuth;
    }

    private static void TrimExcess(Farmhouse farm, Farmland field)
    {
        int native = NativeMax(farm, FarmerStatueActive());
        while (farm.farmlands is { } fields && fields.Count > native)
        {
            int count = fields.Count;
            if (!FieldBelongsTo(field, farm) || field.child != null) field = FindLeaf(farm);
            if (field == null) break;
            field.Unlink();
            if (fields.Count >= count) break;
            field = null;
        }
    }

    private static void RestoreIslandSnapshot()
    {
        var savedActors = _record.MuNiuOperators?.FindAll(actor => actor != null && actor.Land == _land);
        var savedTools = _record.MuNiuTools?.FindAll(tool => tool != null && tool.Land == _land);
        var matches = new List<(int SavedIndex, int LiveIndex)>();
        if (savedActors?.Count > 0)
        {
            var farms = new List<Farmhouse>();
            var farmXs = new List<float>();
            var nativeFarms = _kingdom.GetFarmHouses();
            if (nativeFarms != null)
                foreach (var farm in nativeFarms)
                {
                    if (!FarmAvailable(farm, _layer)) continue;
                    farms.Add(farm);
                    farmXs.Add(farm.transform.position.x);
                }
            FarmSpecialistCitizen.MatchNearestIndices(savedActors.ConvertAll(actor => actor.FarmX), farmXs,
                FarmMatchDistance, matches);
            var targets = new List<(Farmhouse Farm, float ActorX)>();
            foreach (var (saved, live) in matches) targets.Add((farms[live], savedActors[saved].ActorX));
            var farmers = new List<Farmer>();
            var farmerXs = new List<float>();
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
                        || FarmSpecialistCitizen.IsTemporaryOrPlayerControlled(farmer)) continue;
                    farmers.Add(farmer);
                    farmerXs.Add(farmer.transform.position.x);
                }
            FarmSpecialistCitizen.MatchNearestIndices(targets.ConvertAll(target => target.ActorX), farmerXs,
                ActorMatchDistance, matches);
            foreach (var (saved, live) in matches)
                _reassignNeeded |= BindOperator(farmers[live], targets[saved].Farm);
        }

        if (savedTools?.Count > 0)
        {
            var tools = new List<DroppableTool>();
            var xs = new List<float>();
            foreach (var tool in _layer.GetComponentsInChildren<DroppableTool>(false))
            {
                if (tool == null || !tool.isActiveAndEnabled || tool.pickedUp || tool.parentShopRef != null
                    || FarmSpecialistCitizen.IsSpecialistTool(tool) || !tool.CompareTag("Scythe")) continue;
                tools.Add(tool);
                xs.Add(tool.transform.position.x);
            }
            FarmSpecialistCitizen.MatchNearestIndices(savedTools.ConvertAll(tool => tool.ToolX), xs, ToolMatchDistance, matches);
            var sprite = ZhugeVisuals.MuNiuTool();
            foreach (var (saved, live) in matches)
                FarmSpecialistCitizen.TrackExistingTool(tools[live], Kind, sprite);
        }
        _pendingRebindLand = -1;
    }

    private static void DestroyDust(DustGrain[] dust)
    {
        foreach (var grain in dust)
            if (grain.Renderer != null)
            {
                ZhugeVisuals.SetEnabled(grain.Renderer, false);
                Object.Destroy(grain.Renderer.gameObject);
            }
    }

    internal static void Clear(string reason, bool unlinkOnDisable = false)
    {
        bool restoreNative = CanWriteFields();
        var crews = new List<Crew>(Crews.Values);
        Crews.Clear();
        FarmSpecialistCitizen.Clear(restoreNative: true, kind: Kind, resumeBehaviour: restoreNative);
        foreach (var crew in crews)
        {
            if (restoreNative && unlinkOnDisable && FarmAvailable(crew.Farm, _layer))
                TrimExcess(crew.Farm, crew.Field);
            DestroyDust(crew.Dust);
        }
        if (restoreNative && crews.Count > 0 && unlinkOnDisable) _kingdom.ReassignFarms();
        _kingdom = null;
        _layer = null;
        _reference = null;
        _record = null;
        _land = _pendingRebindLand = -1;
        _townLeftX = _townRightX = null;
        _reassignNeeded = false;
        _clock = _nextScan = _nextThreatScan = 0f;
        Threats.Clear();
        SameSideXs.Clear();
        Removed.Clear();
        ZhugeVisuals.ReleaseMuNiuClod();
    }
}
#endif
