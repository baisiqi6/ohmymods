using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;
#if ANDROID
using Il2CppCoatsink.Common;
using PayAction = Il2CppSystem.Action<Il2Cpp.Player>;
#elif IL2CPP
using Coatsink.Common;
using PayAction = Il2CppSystem.Action<Player>;
#else
using Coatsink.Common;
using PayAction = System.Action<Player>;
#endif
#if IL2CPP
using Il2CppInterop.Runtime.Injection;
#endif
using Object = UnityEngine.Object;
using Policy = KingdomEnhancedMod.MetroOutpostPolicy;
using Codec = KingdomEnhancedMod.MetroOutpostSync;
using Visuals = KingdomEnhancedMod.MetroOutpostVisuals;

namespace KingdomEnhancedMod;

internal static class PatchWorld_MetroOutpost
{
    private sealed class Actor
    {
        internal MetroUnit Unit;
        internal SpriteRenderer View;
        internal float X, Elapsed, LeisureAt, BuffUntil, MolotovAt, RepairAt, ResupplyAt, HurtAt, ReloadDuration, ThrowX;
        internal MetroAction Action;
        internal bool FacingLeft, Pickaxe, Thrown;
        internal int Shots, MagazineShots;
        internal int HP => Unit.HP;
        internal int Frame => Policy.Animation(Unit.Role, Action).Frame(Action == MetroAction.Reload ? Elapsed * 2.2f / ReloadDuration : Elapsed);
    }
    private sealed class Sign
    {
        internal MetroRole Role;
        internal SpriteRenderer View;
        internal MetroOutpostPurchaseOwner Owner;
        internal PayableComponent Payable;
        internal PayAction Callback, Started;
        internal float X => View.transform.position.x;
        internal int Price => Policy.Price(Role);
    }
    private readonly record struct Threat(Enemy Enemy, Damageable Damage, float X, bool Heavy);
    private static readonly List<Actor> Actors = new();
    private static readonly List<Threat> Enemies = new();
    private static readonly Dictionary<IntPtr, float> WireContacts = new();
    private static readonly List<(float At, float X, IntPtr Source)> Fires = new();
    private static readonly SpriteRenderer[] WireViews = new SpriteRenderer[2];
    private static readonly Sign[] Signs = new Sign[2];
    private static readonly Dictionary<uint, Codec.Result> Receipts = new();
    private static readonly Queue<(byte Kind, Codec.Purchase Purchase)> Requests = new();
    private static readonly List<Codec.Fx> RemoteFx = new();
    private static MetroOutpostSaveDocument.Island _island;
    private static Codec.State? _remote;
    private static Transform _layer, _unloadingLayer;
    private static SpriteRenderer _building, _mound;
    private static GameObject _firePrefab;
    private static int _land = -1, _generation, _initialCoins;
    private static uint _revision, _remoteRevision, _purchaseId;
    private static bool _host, _registered, _warned, _boarding, _fireSearched, _armApproved, _breachLockShook;
    private static float _breach, _nextDust, _nextScan, _nextSnapshot, _nextSite, _nextPrepare, _armDeadline, _remoteDeadline, _retryAt;
    private static Codec.Purchase? _arm, _pending, _remoteArm;
    private static Codec.Result? _armResult, _receipt;
    private static Sign _armSign;
    private static Player _armPlayer;
    private static Wallet _pendingWallet;
    private static float _min, _max, _ground;
    internal static bool Enabled => ModConfig.Enabled?.Value == true && ModConfig.MetroOutpostEnabled?.Value == true;
    private static bool Host => MetroOutpostPersistence.Host;
    private static Managers ManagersNow => Managers.Inst;
    private static Kingdom KingdomNow => ManagersNow?.kingdom;
    private static bool Online => NetworkBigBoss.IsOnline;
    private static float Now => Time.time;
    private static float NetNow => Time.unscaledTime;
    private static bool Active
    {
        get
        {
            var game = ManagersNow?.game;
            return Enabled && game != null && !IslandSaveData.isSavingGame &&
                (game.state is Game.State.Playing or Game.State.NetworkClientPlaying && Time.timeScale > 0
                || game.state == Game.State.Menu && Online && (Host ? NetworkBigBoss.IsClientPresent : NetworkBigBoss.HasClientCaughtUp));
        }
    }
    internal static int CountLive(MetroRole role)
    {
        if (!Enabled || _layer == null || _layer != ManagersNow?.world?.gameLayer
            || _land != ManagersNow?.game?.currentLand || _host != Host) return 0;
        return Host ? _island?.Units.Count(u => u.Role == role && u.HP > 0) ?? 0
            : _remote?.Actors.Count(a => a.Unit.Role == role && a.Unit.HP > 0) ?? 0;
    }

    internal static void Tick()
    {
        try { TickCore(); }
        catch (Exception e) { Warn(e); }
    }
#if BIE6 && !ANDROID
    internal static bool TryGetBreachedOutpostX(out float x)
    {
        x = 0f;
        if (!Enabled || _layer == null || _layer != ManagersNow?.world?.gameLayer
            || _land != ManagersNow?.game?.currentLand || _island?.Breached != true || !_island.X.HasValue || _building == null)
            return false;
        x = _island.X.Value;
        return true;
    }
#endif
    private static void TickCore()
    {
#if BIE6 && !ANDROID
        if (UndergroundLandRuntime.IsCurrentLandUnderground()) { if (_layer != null) ClearAll(); return; }
#endif
        ProcessResults();
        if (!Enabled)
        {
            if (_layer != null) ClearAll();
            if (Host) ProcessRequests();
            return;
        }
        var managers = ManagersNow; var k = managers?.kingdom; var layer = managers?.world?.gameLayer;
        var ground = World.GroundCollider;
        if (!Active || layer == null || layer == _unloadingLayer || k == null || !k.HasBorderLoaded || ground == null || !ground.enabled) return;
        _unloadingLayer = null;
        int land = managers.game.currentLand;
        if (_layer != layer || _land != land || _host != Host)
        {
            ClearAll(); _layer = layer; _land = land; _host = Host;
        }
        if (!_registered)
        {
            CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelMetroOutpost, Receive,
                (p, g) => { if (p == 1 && g == _generation) ResetNetwork(); }, ResetNetwork);
            _registered = true;
        }
        if (!WorldBoundsCompat.TryGetPlayableBounds(out _min, out _max)) return;
        _ground = ground.bounds.max.y;
        if (!Visuals.Ready)
        {
            if (Now < _nextPrepare) return;
            _nextPrepare = Now + 1f;
            if (!Visuals.Prepare(layer, k, _ground)) return;
        }
        Visuals.Tick(Now);
        if (!_host) { TickClient(); return; }
        if (_boarding) return;
        if (_island == null) _island = MetroOutpostPersistence.Load(land);
        if (_island == null) return;
        if (!_island.X.HasValue && Now >= _nextSite)
        {
            _nextSite = Now + 1f;
            if (k.castle != null && k.castle.level >= Castle.Level.Castle5 && TrySite(managers, k, out float site))
            {
                var next = _island.Copy(); next.X = site;
                if (MetroOutpostPersistence.Store(_land, next, false)) _island = next;
            }
        }
        // Carried personnel remain useful on a destination island before its outpost is unlocked.
        ReconcileActors(k);
        float dt = Mathf.Clamp(Time.deltaTime, 0, .15f);
        if (_island.X.HasValue)
        {
            EnsureBuilding(_island.X.Value, _island.Variant);
            if (_island.Breached) { _breach = Policy.BreachDuration; _breachLockShook = true; }
            else if (_breach > 0 || k.castle != null && k.castle.level >= Castle.Level.Castle5 && NearPlayer(k, _island.X.Value))
            {
                if (_breach == 0)
                {
                    _breach = .001f;
                    PlayBreachSound(_island.X.Value);
                    var player = k.playerOne != null ? k.playerOne : k.playerTwo;
                    if (player != null) CameraMarshaller.Inst?.GetClosestCamera(player.transform)?.Shake(.08f, .65f, true);
                }
                float prevBreach = _breach;
                _breach = Math.Min(Policy.BreachDuration, _breach + dt);
                if (!_breachLockShook && prevBreach < 2.3f && _breach >= 2.3f)
                {
                    _breachLockShook = true;
                    var player = k.playerOne != null ? k.playerOne : k.playerTwo;
                    if (player != null && Math.Abs(player.transform.position.x - _island.X.Value) <= 12f)
                        CameraMarshaller.Inst?.GetClosestCamera(player.transform)?.Shake(.055f, .28f, true);
                }
                if (Now >= _nextDust && _breach < 2.3f)
                {
                    _nextDust = Now + .32f;
                    Emit(MetroFx.Dust, _island.X.Value + UnityEngine.Random.Range(-1f, 1f), _island.X.Value);
                }
                if (_breach >= Policy.BreachDuration)
                {
                    var next = _island.Copy(); next.Breached = true;
                    if (MetroOutpostPersistence.Store(_land, next)) _island = next;
                }
            }
            Visuals.Breach(_building, _mound, _island.Variant, _breach);
            if (_island.Breached) EnsureSigns(_island.X.Value, _island.Variant, _island.Units);
        }
        if (Actors.Count > 0 || _island.Wire.Any(w => w.State != MetroWireState.Absent))
        {
            if (Now >= _nextScan) { Scan(managers); _nextScan = Now + .12f; }
            TickWires(managers, k);
            foreach (var actor in Actors) Simulate(actor, k, dt);
        }
        for (int i = Fires.Count - 1; i >= 0; i--)
        {
            var f = Fires[i]; if (Now < f.At) continue;
            SpawnFire(f.X, f.Source); Fires.RemoveAt(i);
        }
        ProcessRequests();
        if (NetNow >= _nextSnapshot)
        {
            _nextSnapshot = NetNow + .15f; SendSnapshot();
        }
    }
    private static bool BuildingUnderConstruction(WorkableBuilding building) =>
#if IL2CPP
        building._constructionBuilding != null
        && building._constructionBuilding._currentBuildPoints < building._constructionBuilding._buildPoints;
#else
        building.UnderConstruction;
#endif
    private static Wall StandingWall(GameObject wallObject)
    {
        if (wallObject == null || !wallObject.activeInHierarchy) return null;
        var wall = wallObject.GetComponent<Wall>();
        return wall != null && wall._workableBuilding != null && !BuildingUnderConstruction(wall._workableBuilding)
            && wall._damageable != null && !wall._damageable.isDead && wall._damageable.hitPoints > 0 ? wall : null;
    }
    private static Wall Outer(Kingdom k, bool left)
    {
        var side = left ? Side.Left : Side.Right;
        return StandingWall(k.outerWall?[side]) ?? StandingWall(k.intactWall?[side]);
    }
    private static float WallX(Kingdom k, bool left)
    {
        var wall = Outer(k, left);
        return wall != null ? wall.transform.position.x : k.campfirePosition + (left ? -1 : 1) * k.minKingdomExtents;
    }
    private static float IntactWallX(Kingdom k, bool left)
    {
        var wall = k.intactWall[left ? Side.Left : Side.Right];
        return wall != null && wall.activeInHierarchy ? wall.transform.position.x : k.campfirePosition + (left ? -1 : 1) * k.minKingdomExtents;
    }
    private static bool NearPlayer(Kingdom k, float x) => new[] { k.playerOne, k.playerTwo }.Any(p => p != null && p.hasCrown && Math.Abs(p.transform.position.x - x) <= 7f);
    private static bool TrySite(Managers managers, Kingdom k, out float result)
    {
        result = 0; float center = k.campfirePosition;
        float lo = Math.Max(_min + 3.1f, IntactWallX(k, true) + 3.1f), hi = Math.Min(_max - 3.1f, IntactWallX(k, false) - 3.1f);
        var occupied = new List<(float X, float Radius)>();
        foreach (var payable in managers.payables.AllPayables)
        {
            if (payable == null || !payable.isActiveAndEnabled || !payable.transform.IsChildOf(_layer)) continue;
            if (payable.GetComponent<Steed>() != null || payable.GetComponent<PayablePlayer>() != null || payable.GetComponent<PayableBush>() != null) continue;
            float distance = payable.payablePlacementExclusionDistance;
            if (payable.GetComponent<PayableShop>() != null || payable.GetComponent<CitizenHousePayable>() != null) distance = Math.Max(distance, 2.4f);
            if (distance > 0) occupied.Add((payable.PayableExclusionPoint(), distance));
        }
        foreach (var blocker in managers.payables._allBlockers)
            if (blocker != null && blocker.isActiveAndEnabled && blocker.transform.IsChildOf(_layer))
                occupied.Add((blocker.GetExclusionPoint(), blocker.exclusionDistance));
        foreach (var spawner in _layer.GetComponentsInChildren<MerchantSpawner>(false))
            if (spawner != null) occupied.Add((spawner.transform.position.x, 2.4f));
        foreach (var portal in k.AllPortals)
            if (portal != null && portal.gameObject.activeInHierarchy) occupied.Add((portal.transform.position.x, 2.4f));
        foreach (var r in _layer.GetComponentsInChildren<SpriteRenderer>(false))
        {
            if (r == null) continue;
            string name = r.gameObject.name;
            if (name.StartsWith("KEM_Zhuge", StringComparison.Ordinal) || name.StartsWith("KEM_Trading", StringComparison.Ordinal)
                || name.StartsWith("KEM_Citizen", StringComparison.Ordinal) || name.StartsWith("KEM_Caravan", StringComparison.Ordinal) || name.StartsWith("KEM_PortalMarket", StringComparison.Ordinal) || name.StartsWith("KEM_PalaceVisibleEntry", StringComparison.Ordinal))
                occupied.Add((r.transform.position.x, 2.4f));
        }
        float castleX = k.castle.transform.position.x;
        for (float d = 6.5f; d <= Math.Max(center - lo, hi - center); d += .75f)
            foreach (int sign in new[] { _island.Variant == 1 ? -1 : 1, _island.Variant == 1 ? 1 : -1 })
            {
                float x = center + d * sign;
                if (x < lo || x > hi || Math.Abs(x - castleX) < 6 || occupied.Any(p => Math.Abs(p.X - x) < p.Radius + 3.1f)
                    || managers.payables.OverlapsAnyExclusions(x, 3.1f, false)) continue;
                bool forest = false;
                foreach (var f in managers.world.forests)
                    if (f != null) { var region = f.GetRegion(); if (x + 3.1f > region.xMin && x - 3.1f < region.xMax) { forest = true; break; } }
                if (!forest) { result = x; return true; }
            }
        return false;
    }
    private static void EnsureBuilding(float x, int variant)
    {
        if (_building != null) return;
        _building = Visuals.Create(_layer, "Outpost", Visuals.Building, 3 + variant, x, _ground, true);
        // Reserve the chosen footprint through the native shop-planning blocker.
        _building.gameObject.SetActive(false);
        var blocker = _building.gameObject.AddComponent<PayableBlocker>();
        blocker.exclusionDistance = 3.1f; blocker.exclusionOffset = Vector2.zero;
        _building.gameObject.SetActive(true);
        _mound = Visuals.Create(_layer, "Mound", Visuals.Mound, 0, x, _ground, true);
    }
    private static void ReconcileActors(Kingdom k)
    {
        foreach (var actor in Actors.ToArray())
            if (!_island.Units.Contains(actor.Unit)) { Visuals.Destroy(actor.View); Actors.Remove(actor); }
        foreach (var unit in _island.Units)
            if (!Actors.Any(a => a.Unit == unit)) CreateActor(unit, Anchor(k, unit));
    }
    private static Actor CreateActor(MetroUnit unit, float x)
    {
        var a = new Actor
        {
            Unit = unit,
            X = x,
            FacingLeft = unit.Left,
            LeisureAt = Now + Policy.Leisure(UnityEngine.Random.value),
            View = Visuals.Create(_layer, unit.Role.ToString(), unit.Role == MetroRole.Trooper ? Visuals.Trooper : Visuals.Engineer, 0, x, _ground)
        };
        Actors.Add(a); return a;
    }
    private static float Anchor(Kingdom k, MetroUnit unit)
    {
        float wall = WallX(k, unit.Left), center = k.campfirePosition;
        int rank = unit.Role == MetroRole.Engineer ? 0 : _island.Units.Count(u => u.Role == unit.Role && u.Left == unit.Left && u.Id < unit.Id) + 1;
        return ForeignMercenaryPolicy.ComputeAnchorX(center, wall, unit.Left ? MercSide.Left : MercSide.Right, rank);
    }
    private static void Scan(Managers m)
    {
        Enemies.Clear();
        var all = m.enemies?._enemies; if (all == null) return;
        foreach (var enemy in all)
        {
            if (enemy == null || !enemy.IsThreat || enemy.IsDespawning || enemy.shouldRetreat || !Alive(enemy.Damageable)) continue;
            Enemies.Add(new(enemy, enemy.Damageable, enemy.transform.position.x,
                Policy.IsHeavyEnemyType((int)HeavyShieldRuntime.EnemyTypeOf(enemy))));
        }
        foreach (var id in WireContacts.Keys.Where(id => WireContacts[id] + 1f < Now).ToArray()) WireContacts.Remove(id);
    }
    private static bool Alive(Damageable d) => d != null && !d.isDead;
    private static bool ThreatAt(float x, float range) => Enemies.Any(e => Alive(e.Damage) && Math.Abs(e.X - x) <= range);
    private static bool Nearest(Actor a, float range, out Threat target)
    {
        target = default; float best = range; bool found = false;
        foreach (var e in Enemies)
        {
            float distance = Math.Abs(e.X - a.X);
            if (distance > best || !Alive(e.Damage)) continue;
            best = distance; target = e; found = true;
        }
        return found;
    }
    private static void Set(Actor a, MetroAction action)
    {
        if (a.Action == action) return;
        a.Action = action; a.Elapsed = 0;
        if (action == MetroAction.Burst) a.Shots = 0;
        if (action == MetroAction.Throw) a.Thrown = false;
    }
    private static bool Move(Actor a, float x, MetroAction action, float dt)
    {
        x = Math.Clamp(x, _min, _max);
        if (Math.Abs(x - a.X) < .05f) return false;
        Set(a, action); a.FacingLeft = x < a.X;
        float speed = action == MetroAction.Retreat ? Policy.Retreat : action == MetroAction.Run ? Policy.Run : Policy.Walk;
        a.X = Mathf.MoveTowards(a.X, x, speed * dt); return true;
    }
    private static void Simulate(Actor a, Kingdom k, float dt)
    {
        if (a.HP <= 0) return;
        a.Elapsed += dt;
        float wallX = WallX(k, a.Unit.Left), anchor = Anchor(k, a.Unit);
        bool left = a.Unit.Left;
        var wall = Outer(k, left);
        bool threat = ThreatAt(wallX, 7f);
        bool daylight = k.isDaytime;
        bool retreat = left ? a.X < wallX - .15f : a.X > wallX + .15f;
        // Construction may stand outside the wall, but returns immediately when threatened.
        if (retreat && (a.Unit.Role == MetroRole.Trooper || threat || !daylight || wall == null))
            Move(a, anchor, MetroAction.Retreat, dt);
        else if (a.Unit.Role == MetroRole.Trooper) Trooper(a, k, wallX, anchor, threat, daylight, dt);
        else Engineer(a, k, wall, wallX, anchor, threat, daylight, dt);
        Visuals.Pose(a.View, a.Unit.Role, a.Frame, a.FacingLeft, a.X);
    }
    private static void Leisure(Actor a, bool daylight, bool threat)
    {
        if ((a.Action == MetroAction.LeisureA || a.Action == MetroAction.LeisureB) && daylight && !threat && a.Elapsed < Policy.Animation(a.Unit.Role, a.Action).Duration) return;
        if (daylight && !threat && Now >= a.LeisureAt)
        {
            Set(a, UnityEngine.Random.value < .5f ? MetroAction.LeisureA : MetroAction.LeisureB);
            a.LeisureAt = Now + Policy.Leisure(UnityEngine.Random.value);
        }
        else Set(a, threat ? MetroAction.Guard : MetroAction.Idle);
    }
    private static void Trooper(Actor a, Kingdom k, float wallX, float anchor, bool threat, bool daylight, float dt)
    {
        bool buff = Now < a.BuffUntil;
        if (a.Action == MetroAction.Burst)
        {
            int shots = Policy.BurstShots(a.Elapsed);
            while (a.Shots < shots && a.MagazineShots < Policy.MagazineCapacity)
            {
                a.Shots++;
                a.MagazineShots++;
                if (Nearest(a, 10f, out var e))
                {
                    a.FacingLeft = e.X < a.X;
                    if (e.Damage.IsDamagedBy(DamageSource.Bolt)) CombatDamage.Submit(e.Damage, 1, a.View.gameObject, DamageSource.Bolt);
                    Emit(MetroFx.Shot, a.X, e.X);
                }
            }
            if (a.Elapsed < Policy.Animation(a.Unit.Role, a.Action).Duration) return;
            if (a.MagazineShots >= Policy.MagazineCapacity)
            {
                a.ReloadDuration = Policy.Reload(buff); Set(a, MetroAction.Reload); return;
            }
            Set(a, MetroAction.Guard);
        }
        if (a.Action == MetroAction.Reload)
        {
            if (a.Elapsed < a.ReloadDuration) return;
            a.MagazineShots = 0; Set(a, MetroAction.Guard);
        }
        if (a.MagazineShots >= Policy.MagazineCapacity)
        {
            a.ReloadDuration = Policy.Reload(buff);
            Set(a, MetroAction.Reload);
            return;
        }
        if (a.Action == MetroAction.Throw)
        {
            if (!a.Thrown && a.Elapsed >= .56f)
            {
                a.Thrown = true; Emit(MetroFx.Molotov, a.X, a.ThrowX);
                Fires.Add((Now + .75f, a.ThrowX, a.View.Pointer));
            }
            if (a.Elapsed < Policy.Animation(a.Unit.Role, a.Action).Duration) return;
            Set(a, MetroAction.Guard);
        }
        if (Move(a, anchor, threat ? MetroAction.Run : MetroAction.Walk, dt)) return;
        var outside = Enemies.Where(e => Alive(e.Damage) && (a.Unit.Left ? e.X < wallX : e.X > wallX) && Math.Abs(e.X - wallX) < 5f).ToArray();
        if (Now >= a.MolotovAt && Policy.ShouldThrow(outside.Length, outside.Any(e => e.Heavy && Math.Abs(e.X - wallX) < 2f)))
        {
            a.MolotovAt = Now + Policy.MolotovCooldown(buff); a.ThrowX = Math.Clamp(outside.Average(e => e.X), _min, _max);
            a.FacingLeft = a.ThrowX < a.X; Set(a, MetroAction.Throw); return;
        }
        if (Nearest(a, 10f, out var target))
        {
            a.FacingLeft = target.X < a.X; Set(a, MetroAction.Burst); return;
        }
        Leisure(a, daylight, threat);
    }
    private static void Engineer(Actor a, Kingdom k, Wall wall, float wallX, float anchor, bool threat, bool daylight, float dt)
    {
        int side = a.Unit.Left ? 0 : 1;
        var wire = _island.Wire[side];
        int day = ManagersNow.director.CurrentIslandDays;
        if (wall != null && wall._damageable != null && wall._damageable.hitPoints > 0 && wall._damageable.hitPoints < wall.GetTotalMaxHitPoints())
        {
            if (Move(a, anchor, MetroAction.Run, dt)) return;
            if (Now >= a.RepairAt)
            {
                a.Pickaxe = !a.Pickaxe; Set(a, a.Pickaxe ? MetroAction.Pickaxe : MetroAction.Weld); a.RepairAt = Now + .8f;
                if (!a.Pickaxe) Emit(MetroFx.Weld, wallX, wallX);
                var damage = wall._damageable; int max = wall.GetTotalMaxHitPoints();
                damage.hitPoints = Math.Min(max, damage.hitPoints + 1);
                wall.UpdateGraphics();
                if (damage.hitPoints == max) { wall.fullyRepaired = true; k.RemoveWork(wall); k.CalculateBordersNow(); }
            }
            return;
        }
        if (wall != null && daylight && !threat && Policy.CanLay(wire, day))
        {
            float x = Math.Clamp(Policy.WireTargetX(wallX, a.Unit.Left), _min, _max);
            if (Move(a, x, MetroAction.Walk, dt)) return;
            if (a.Action != MetroAction.Dig && a.Action != MetroAction.LayWire) Set(a, MetroAction.Dig);
            if (a.Action == MetroAction.Dig && a.Elapsed >= 1.8f) Set(a, MetroAction.LayWire);
            if (a.Action == MetroAction.LayWire && a.Elapsed >= Policy.Animation(a.Unit.Role, a.Action).Duration)
            {
                var next = _island.Copy(); next.Wire[side] = new(x, Policy.WireHP, -1);
                if (MetroOutpostPersistence.Store(_land, next)) _island = next;
                Set(a, MetroAction.Walk);
            }
            return;
        }
        if (Move(a, anchor, threat ? MetroAction.Retreat : MetroAction.Walk, dt)) return;
        if (a.Action == MetroAction.Resupply && a.Elapsed < Policy.Animation(a.Unit.Role, a.Action).Duration) return;
        if (Now >= a.ResupplyAt && Actors.Any(t => t.Unit.Role == MetroRole.Trooper && t.Unit.Left == a.Unit.Left && Math.Abs(t.X - a.X) < 4f))
        {
            a.ResupplyAt = Now + 10f; Set(a, MetroAction.Resupply); Emit(MetroFx.Resupply, a.X, a.X);
            foreach (var t in Actors)
                if (t.Unit.Role == MetroRole.Trooper && t.Unit.Left == a.Unit.Left && Math.Abs(t.X - a.X) < 4f) t.BuffUntil = Now + Policy.BuffDuration;
            return;
        }
        Leisure(a, daylight, threat);
    }
    private static Codec.Wire WireState(int side)
    {
        var w = _island.Wire[side];
        var builder = Actors.FirstOrDefault(a => a.Unit.Role == MetroRole.Engineer && a.Unit.Left == (side == 0) && a.Action is MetroAction.Dig or MetroAction.LayWire);
        return builder != null ? new(MetroWireState.Construction, builder.X, 0) : new(w.State, w.X, w.HP);
    }
    private static void DrawWire(int side, Codec.Wire wire)
    {
        if (wire.State == MetroWireState.Absent) { Visuals.Destroy(WireViews[side]); WireViews[side] = null; return; }
        var view = WireViews[side];
        int frame = wire.State == MetroWireState.Construction ? 0 : wire.State == MetroWireState.Intact ? 1 : 2;
        if (view == null) WireViews[side] = Visuals.Create(_layer, "Wire", Visuals.Wire, frame, wire.X, _ground);
        else { Visuals.Frame(view, Visuals.Wire, frame); var p = view.transform.position; p.x = wire.X; view.transform.position = p; }
    }
    private static void TickWires(Managers managers, Kingdom k)
    {
        int day = managers.director.CurrentIslandDays;
        for (int side = 0; side < 2; side++)
        {
            bool left = side == 0;
            var w = _island.Wire[side];
            bool hasWall = Outer(k, left) != null;
            if (hasWall && Policy.IsWireDisplaced(w, WallX(k, left), left) || Policy.IsWireResetByDay(w, day))
            {
                var cleared = _island.Copy(); cleared.Wire[side] = new(0, 0, -1);
                if (MetroOutpostPersistence.Store(_land, cleared, false)) _island = cleared;
                w = _island.Wire[side];
            }
            float hp = w.HP;
            if (hp > 0)
                foreach (var enemy in Enemies)
                {
                    if (!Alive(enemy.Damage) || Math.Abs(enemy.X - w.X) > .65f) continue;
                    var mover = enemy.Enemy.GetComponent<Mover>();
                    if (mover != null) mover.SetSpeedMultiplier(Policy.WireSpeed, Policy.WireSpeedDuration);
                    if (WireContacts.TryGetValue(enemy.Enemy.Pointer, out float at) && at > Now) continue;
                    WireContacts[enemy.Enemy.Pointer] = Now + 1f;
                    hp = Math.Max(0, hp - Policy.WireDamage(enemy.Heavy));
                    if (hp <= 0) break;
                }
            if (hp != w.HP)
            {
                var next = _island.Copy(); next.Wire[side] = w with { HP = hp, BrokenDay = hp <= 0 ? day : -1 };
                if (MetroOutpostPersistence.Store(_land, next, hp <= 0)) _island = next;
            }
            DrawWire(side, WireState(side));
        }
    }
    private static void SpawnFire(float x, IntPtr source)
    {
        if (!_fireSearched)
        {
            _fireSearched = true;
            foreach (var barrel in Resources.FindObjectsOfTypeAll<OilBarrel>())
            {
                if (barrel == null || barrel.damagingAreaPrefab == null) continue;
                var resolved = BiomeData.GetAssetSwap(barrel.damagingAreaPrefab);
                if (resolved != null && Pool.GetPoolFromPrefabAsset(resolved) != null) { _firePrefab = barrel.damagingAreaPrefab; break; }
            }
        }
        if (_firePrefab == null) { _fireSearched = false; return; }
        var prefab = BiomeData.GetAssetSwap(_firePrefab);
        if (prefab == null || Pool.GetPoolFromPrefabAsset(prefab) == null) { _firePrefab = null; _fireSearched = false; return; }
        var position = new Vector3(x, .73f, -.5f);
        ZhugeEastWindRuntime.BeginExternalFire(source, _firePrefab, position);
        try { Pool.SpawnGO(_firePrefab, position, Quaternion.identity); }
        finally { ZhugeEastWindRuntime.EndExternalFire(source); }
    }
    private static void EnsureSigns(float x, int variant, IReadOnlyCollection<MetroUnit> roster)
    {
        for (int i = 0; i < Signs.Length; i++)
        {
            var role = (MetroRole)i; bool full = roster.Count(u => u.Role == role) >= Policy.Cap(role);
            if (full) { RemoveSign(i); continue; }
            if (Signs[i] != null) continue;
#if IL2CPP
            if(!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(MetroOutpostPurchaseOwner)))
                ClassInjector.RegisterTypeInIl2Cpp(typeof(MetroOutpostPurchaseOwner),new RegisterTypeOptions{Interfaces=new[]{typeof(IPayableComponentOwner)}});
#endif
            var offset = Policy.SignAnchor(variant, role);
            // The payment origin follows the painted sign; the native coin indicator is sufficient.
            var view = Visuals.Create(_layer, "Recruit_" + role, role == MetroRole.Trooper ? Visuals.Trooper : Visuals.Engineer, 0, x + offset.X, _ground + offset.Y);
            view.enabled = false; view.gameObject.SetActive(false);
            var sign = new Sign { Role = role, View = view }; Signs[i] = sign;
            sign.Owner = view.gameObject.AddComponent<MetroOutpostPurchaseOwner>();
            sign.Callback = (PayAction)((Player p) => Complete(sign, p)); sign.Started = (PayAction)((Player p) => Arm(sign, p));
            var payable = sign.Payable = view.gameObject.AddComponent<PayableComponent>();
#if MONO
            payable.OnTransactionStartedCallback+=sign.Started;payable.Init(sign.Owner);
#else
            payable.add_OnTransactionStartedCallback(sign.Started); payable.Init(sign.Owner.Cast<IPayableComponentOwner>());
#endif
            payable.Price = sign.Price; payable.Currency = CurrencyType.Coins; payable.priceIncrease = 0;
            payable.indicatorSpacing = .4f; payable.indicatorOffset = Vector2.zero; payable.playerPayPointOffset = Vector2.zero;
            payable.playerPayDistance = .85f; payable.payablePlacementExclusionDistance = 0; payable.needsNewNetId = false;
            payable.repositionInSplitScreen = false; payable.glowOnSelect = false;
            view.gameObject.SetActive(true);
        }
    }
    private static Sign Owner(IntPtr ptr) => Signs.FirstOrDefault(s => s?.Owner != null && s.Owner.Pointer == ptr);
    private static Sign FindPayable(IntPtr ptr) => Signs.FirstOrDefault(s => s?.Payable != null && s.Payable.Pointer == ptr);
    internal static PayAction Callback(IntPtr ptr) => Owner(ptr)?.Callback;
    internal static bool CanPay(IntPtr ptr, Player p) => p != null && p.hasLocalAuthority && Eligible(Owner(ptr), p)
        && (Host || p.playerId == 1 && _remoteRevision != 0 && _pending == null);
    private static bool Eligible(Sign sign, Player p, float margin = 0)
    {
        if (!Active || sign == null || p == null || !p.hasCrown || p.IsPetrified || p.isGliding || p.actionState == Player.ActionState.Transformed
            || p.steed?.ShouldBlockPlayerPayment() == true || Math.Abs(p.transform.position.x - sign.X) > 1.15f + margin) return false;
        return Host ? _island?.Breached == true && _island.Units.Count(u => u.Role == sign.Role) < Policy.Cap(sign.Role)
            : _remote is { } state && state.Breach >= Policy.BreachDuration && state.Actors.Count(a => a.Unit.Role == sign.Role) < Policy.Cap(sign.Role);
    }
    private static bool Recruit(Sign sign, Player player)
    {
        if (!Host || !Eligible(sign, player, .45f)) return false;
        var next = _island.Copy();
        if (!Policy.Recruit(next.Units, sign.Role, out var unit) || !MetroOutpostPersistence.Store(_land, next)) return false;
        _island = next;
        try
        {
            CreateActor(unit, sign.X); Emit(MetroFx.Recruit, sign.X, sign.X);
            ManagersNow?.stats?.Increment(Stat.CoinsSpent, sign.Price);
        }
        catch (Exception e) { Warn(e); }
        return true;
    }
    private static void Arm(Sign sign, Player p)
    {
        if (Host || !CanPay(sign.Owner.Pointer, p)) return;
        if (!CoopRpcTransport.TryGetBindingGeneration(1, out _generation)) return;
        if (++_purchaseId == 0) _purchaseId++;
        _arm = new(_land, _purchaseId, sign.Role); _armSign = sign; _armPlayer = p; _armApproved = false; _armDeadline = NetNow + 30f;
        Send(Codec.Arm, Codec.Encode(_arm.Value));
    }
    private static void Complete(Sign sign, Player p)
    {
        if (p == null) return;
        bool accepted = false;
        try
        {
            if (p.hasLocalAuthority && p._completingPayable == sign.Payable && p._floatingCurrency?.Count == sign.Price && Eligible(sign, p))
            {
                if (Host) accepted = Recruit(sign, p);
                else if (_armApproved && _armSign == sign && _armPlayer == p && _arm is { } arm && NetNow < _armDeadline
                    && _pending == null && Send(Codec.Request, Codec.Encode(arm)))
                {
                    _pending = arm; _pendingWallet = p.wallet; _retryAt = NetNow + .5f; accepted = true;
                }
            }
        }
        catch (Exception e) { Warn(e); }
        if (!accepted) Refund(p);
        else if (sign.Payable != null && sign.Payable.interactingPlayer == p) sign.Payable.interactingPlayer = null;
        ClearArm();
    }
    private static void Refund(Player p)
    {
        if (p?._floatingCurrency?.Count > 0) { p.CancelTransaction(); p.DropFloatingCurrency(); }
    }
    private static void ClearArm() { _arm = null; _armSign = null; _armPlayer = null; _armApproved = false; }
    private static void RemoveSign(int i)
    {
        var sign = Signs[i]; if (sign == null) return;
        if (_armSign == sign) ClearArm();
        if (sign.Payable != null)
        {
            sign.Payable.forceBlockPayment = true;
            var k = KingdomNow;
            foreach (var p in new[] { k?.playerOne, k?.playerTwo })
            {
                if (p == null || !p.hasLocalAuthority) continue;
                if (p._completingPayable == sign.Payable || p.selectedPayable == sign.Payable)
                {
                    Refund(p); if (p._completingPayable == sign.Payable) p._completingPayable = null;
                    if (p.selectedPayable == sign.Payable) p.DeselectPayable();
                }
            }
#if MONO
            sign.Payable.OnTransactionStartedCallback-=sign.Started;
#else
            sign.Payable.remove_OnTransactionStartedCallback(sign.Started);
#endif
        }
        Signs[i] = null; Visuals.Destroy(sign.View);
    }
    private static bool Send(byte kind, byte[] bytes) => Online && bytes != null && CoopRpcTransport.Enqueue(1, CoopRpcTransport.ChannelMetroOutpost, kind, bytes);
    private static void Emit(MetroFx kind, float x, float target)
    {
        var fx = new Codec.Fx(_land, kind, x, target); PlayEffect(fx); Send(Codec.Effect, Codec.Encode(fx));
    }
    private static void PlayEffect(Codec.Fx fx)
    {
        Visuals.Play(_layer, fx, Now);
        if (fx.Kind != MetroFx.Recruit) return;
        try
        {
            var peasant = ManagersNow?.holder?.GetCharacterByTag("Peasant");
            peasant?.spawnSound?.Play(new Vector3(fx.X, _ground, 0), false, false, false);
        }
        catch (Exception e) { Warn(e); }
    }
    private static void PlayBreachSound(float x)
    {
        try
        {
            foreach (var sound in Resources.FindObjectsOfTypeAll<AudioEmitter>())
            {
                if (sound == null) continue;
                string name = sound.name;
                if (name.IndexOf("rumble", StringComparison.OrdinalIgnoreCase) < 0
                    && name.IndexOf("earthquake", StringComparison.OrdinalIgnoreCase) < 0) continue;
                sound.Play(new Vector3(x, _ground, 0), false, false, false);
                break;
            }
        }
        catch (Exception e) { Warn(e); }
    }
    private static void SendSnapshot()
    {
        if (!Online || !NetworkBigBoss.HasClientCaughtUp) return;
        if (++_revision == 0) _revision++;
        var rows = Actors.Where(a => a.HP > 0).Select(a => new Codec.Actor(a.Unit, a.Action, (byte)a.Frame, a.FacingLeft, Now < a.BuffUntil, a.X)).ToArray();
        Send(Codec.Snapshot, Codec.Encode(new Codec.State(_land, _revision, _island.X.HasValue, _island.X ?? 0f, (byte)_island.Variant, _breach, WireState(0), WireState(1), rows)));
    }
    private static void Receive(int player, int generation, byte kind, ReadOnlySpan<byte> payload)
    {
        if (player != 1 || generation == 0 || !CoopRpcTransport.TryGetBindingGeneration(1, out int current) || current != generation) return;
        if (_generation != generation) { ResetNetwork(); _generation = generation; }
        if (Host)
        {
            if ((kind == Codec.Arm || kind == Codec.Request) && Codec.TryPurchase(payload, out var purchase) && Requests.Count < 32)
                Requests.Enqueue((kind, purchase));
            return;
        }
        if (kind == Codec.Snapshot && Enabled && Codec.TryDecode(payload, out var state) && state.Land == _land
            && (_remoteRevision == 0 || unchecked((int)(state.Revision - _remoteRevision)) > 0))
        { _remote = state; _remoteRevision = state.Revision; }
        else if (kind == Codec.Effect && Enabled && Codec.TryFx(payload, out var fx) && fx.Land == _land && RemoteFx.Count < 64) RemoteFx.Add(fx);
        else if (kind == Codec.ArmResult && Codec.TryResult(payload, out var arm) && _arm == arm.Purchase) _armResult = arm;
        else if (kind == Codec.Receipt && Codec.TryResult(payload, out var receipt) && _pending == receipt.Purchase) _receipt = receipt;
    }
    private static void ProcessRequests()
    {
        var p = KingdomNow?.playerTwo;
        while (Requests.Count > 0)
        {
            var (kind, request) = Requests.Dequeue(); var sign = Signs[(int)request.Role];
            bool eligible = request.Land == _land && NetworkBigBoss.IsClientPresent && p != null && !p.hasLocalAuthority && Eligible(sign, p, kind == Codec.Request ? .45f : 0);
            if (kind == Codec.Arm)
            {
                bool approved = eligible && p.wallet != null && p.wallet.Coins >= Policy.Price(request.Role) && !Receipts.ContainsKey(request.Id);
                if (approved && _remoteArm != request) { _remoteArm = request; _initialCoins = p.wallet.Coins; _remoteDeadline = NetNow + 30f; }
                Send(Codec.ArmResult, Codec.Encode(new Codec.Result(request, approved)));
            }
            else
            {
                if (!Receipts.TryGetValue(request.Id, out var receipt))
                {
                    bool armed = eligible && _remoteArm == request && NetNow <= _remoteDeadline && p.wallet != null;
                    if (armed && !TradingPostCaravanPolicy.CoinsPaid(_initialCoins, p.wallet.Coins, Policy.Price(request.Role))) continue;
                    bool accepted = armed && Recruit(sign, p);
                    if (_remoteArm == request) _remoteArm = null;
                    Receipts.Add(request.Id, receipt = new(request, accepted));
                }
                if (receipt.Purchase == request) Send(Codec.Receipt, Codec.Encode(receipt));
            }
        }
    }
    private static void ProcessResults()
    {
        if (_armResult is { } arm) { _armResult = null; if (_arm == arm.Purchase) _armApproved = arm.Approved; }
        if (_receipt is { } receipt)
        {
            _receipt = null;
            if (_pending == receipt.Purchase)
            {
                if (!receipt.Approved) _pendingWallet?.AddCurrency(CurrencyType.Coins, Policy.Price(receipt.Purchase.Role));
                _pending = null; _pendingWallet = null;
            }
        }
        if (_pending is { } pending && NetNow >= _retryAt)
        { _retryAt = NetNow + .5f; Send(Codec.Request, Codec.Encode(pending)); }
    }
    private static void TickClient()
    {
        if (_remote is not { } state) return;
        if (state.HasSite)
        {
            EnsureBuilding(state.X, state.Variant);
            if (_breach == 0 && state.Breach >= Policy.BreachDuration) _breachLockShook = true;
            if (_breach == 0 && state.Breach > 0 && state.Breach < Policy.BreachDuration)
            {
                PlayBreachSound(state.X);
                var player = KingdomNow?.playerTwo;
                if (player != null && Math.Abs(player.transform.position.x - state.X) <= 12f)
                    CameraMarshaller.Inst?.GetClosestCamera(player.transform)?.Shake(.08f, .65f, true);
            }
            if (!_breachLockShook && _breach > 0 && _breach < 2.3f && state.Breach >= 2.3f)
            {
                _breachLockShook = true;
                var player = KingdomNow?.playerTwo;
                if (player != null && Math.Abs(player.transform.position.x - state.X) <= 12f)
                    CameraMarshaller.Inst?.GetClosestCamera(player.transform)?.Shake(.055f, .28f, true);
            }
            _breach = state.Breach;
            Visuals.Breach(_building, _mound, state.Variant, state.Breach);
            if (state.Breach >= Policy.BreachDuration) EnsureSigns(state.X, state.Variant, state.Actors.Select(a => a.Unit).ToArray());
        }
        DrawWire(0, state.Left); DrawWire(1, state.Right);
        foreach (var a in Actors.ToArray())
            if (!state.Actors.Any(r => r.Unit.Id == a.Unit.Id && r.Unit.Role == a.Unit.Role)) { Visuals.Destroy(a.View); Actors.Remove(a); }
        foreach (var row in state.Actors)
        {
            var a = Actors.FirstOrDefault(u => u.Unit.Id == row.Unit.Id && u.Unit.Role == row.Unit.Role) ?? CreateActor(row.Unit, row.X);
            a.Unit = row.Unit;
            a.X = Mathf.Lerp(a.X, row.X, Mathf.Clamp01(Time.deltaTime * 12f)); Visuals.Pose(a.View, row.Unit.Role, row.Frame, row.FacingLeft, a.X);
        }
        foreach (var fx in RemoteFx) PlayEffect(fx);
        RemoteFx.Clear();
    }
    private static void ResetNetwork()
    {
        ClearArm(); _remoteArm = null; _armResult = null; _receipt = null; _remote = null; _remoteRevision = 0;
        _generation = 0; Requests.Clear(); Receipts.Clear(); RemoteFx.Clear();
        _pending = null; _pendingWallet = null;
    }
    internal static void Board(MetroOutpostSaveDocument.Island remaining)
    {
        _boarding = true; _island = remaining;
        foreach (var a in Actors.ToArray()) if (!remaining.Units.Contains(a.Unit)) { Visuals.Destroy(a.View); Actors.Remove(a); }
        for (int i = 0; i < Signs.Length; i++) RemoveSign(i);
    }
    internal static void NotifyArrival() { _boarding = false; }
    internal static void OnWorldUnload()
    {
        _unloadingLayer = _layer ?? ManagersNow?.world?.gameLayer;
        ClearAll();
    }
    internal static void ClearAll()
    {
        for (int i = 0; i < Signs.Length; i++) RemoveSign(i);
        foreach (var a in Actors) Visuals.Destroy(a.View); Actors.Clear();
        foreach (var r in WireViews) Visuals.Destroy(r); Array.Clear(WireViews, 0, WireViews.Length);
        Visuals.Destroy(_building); Visuals.Destroy(_mound); _building = _mound = null;
        Visuals.ClearAll(); Enemies.Clear(); WireContacts.Clear(); Fires.Clear();
        ClearArm(); _remote = null; _remoteRevision = 0; RemoteFx.Clear();
        _island = null; _layer = null; _land = -1; _boarding = false; _firePrefab = null; _fireSearched = false; _breachLockShook = false;
        _breach = _nextDust = _nextScan = _nextSnapshot = _nextSite = _nextPrepare = 0;
    }
    internal static void Warn(Exception e)
    {
        if (_warned) return; _warned = true; Debug.LogWarning("[MetroOutpost] " + e);
    }
    // Coin pickups during an armed transaction must not hide the native wallet debit.
    [HarmonyPatch(typeof(Wallet), "SendSuckCurrency")]
    internal static class WalletSendSuckPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Wallet __instance, DroppableCurrency __0)
        {
            if (Host && _remoteArm != null && __instance?._playerRef != null
                && !__instance._playerRef.hasLocalAuthority && __0?.CurrencyType == CurrencyType.Coins)
                _initialCoins++;
        }
    }

    [HarmonyPatch]
    internal static class PaymentHooks
    {
        [HarmonyPatch(typeof(Payable), nameof(Payable.TransactionComplete))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool CompletePayment(Payable __instance)
        {
            var sign = FindPayable(__instance.Pointer); if (sign == null) return true;
            var k = KingdomNow; var p = __instance.interactingPlayer;
            if (p == null && k?.playerOne?._completingPayable == __instance) p = k.playerOne;
            if (p == null && k?.playerTwo?._completingPayable == __instance) p = k.playerTwo;
            Complete(sign, p); return false;
        }
        [HarmonyPatch(typeof(Player), nameof(Player.AddCurrencyToSelectedPayable))]
        [HarmonyPrefix]
        private static bool InsertCoin(Player __instance)
        {
            if (Host || __instance?.selectedPayable == null) return true;
            var sign = FindPayable(__instance.selectedPayable.Pointer); if (sign == null) return true;
            if (_armSign == sign && _armPlayer == __instance && _armApproved && NetNow < _armDeadline) return true;
            if (_armSign != sign || _armPlayer != __instance || NetNow >= _armDeadline) { ClearArm(); __instance.CancelTransaction(); }
            return false;
        }
        [HarmonyPatch(typeof(Payable), "SendInteractingPlayer", new[] { typeof(int) })]
        [HarmonyPrefix] private static bool SendPlayer(Payable __instance) => FindPayable(__instance.Pointer) == null;
        [HarmonyPatch(typeof(Payable), "SendTransactionStarted", new[] { typeof(Player) })]
        [HarmonyPrefix] private static bool SendStarted(Payable __instance) => FindPayable(__instance.Pointer) == null;
    }
    [HarmonyPatch(typeof(Damageable), nameof(Damageable.ReceiveDamage), new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) })]
    internal static class EnemyAttackPatch
    {
        [HarmonyPostfix]
        private static void Postfix(Damageable __instance, int __0, GameObject __1)
        {
            if (Actors.Count == 0 || !Host || !Active || __0 <= 0 || __1 == null || __instance == null || __1.GetComponentInParent<Enemy>() == null) return;
            try
            {
                ApplyEnemyImpact(__instance);
            }
            catch (Exception e) { Warn(e); }
        }
        private static void ApplyEnemyImpact(Damageable victim)
        {
            if (_island == null || victim.GetComponent<Enemy>() != null || victim.GetComponent<Wall>() != null) return;
            float x = victim.transform.position.x;
            var k = KingdomNow; if (k == null) return;
            foreach (var a in Actors)
            {
                if (a.HP <= 0 || Now < a.HurtAt || Math.Abs(a.X - x) > 1.5f) continue;
                var wall = Outer(k, a.Unit.Left);
                if (wall != null)
                {
                    float wallX = wall.transform.position.x;
                    bool actorInside = a.Unit.Left ? a.X >= wallX - .15f : a.X <= wallX + .15f;
                    bool victimOutside = a.Unit.Left ? x < wallX - .05f : x > wallX + .05f;
                    if (actorInside && victimOutside) continue;
                    // Engineers behind a standing wall remain at their post.
                    if (a.Unit.Role == MetroRole.Engineer && actorInside) continue;
                }
                var next = _island.Copy();
                int index = next.Units.FindIndex(u => u.Id == a.Unit.Id);
                if (index < 0) continue;
                var updated = a.Unit with { HP = Math.Max(0, a.HP - 1) };
                if (updated.HP == 0) next.Units.RemoveAt(index);
                else next.Units[index] = updated;
                if (!MetroOutpostPersistence.Store(_land, next, updated.HP == 0)) continue;
                _island = next; a.Unit = updated; a.HurtAt = Now + 1.2f;
                a.X = ForeignMercenaryPolicy.ClampShoveX(a.X, a.Unit.Left ? .35f : -.35f, WallX(k, true), WallX(k, false), _min, _max);
            }
        }
    }
}

#if MONO
public sealed class MetroOutpostPurchaseOwner:MonoBehaviour,IPayableComponentOwner
#else
public sealed class MetroOutpostPurchaseOwner : MonoBehaviour
#endif
{
#if IL2CPP
    public MetroOutpostPurchaseOwner(IntPtr pointer):base(pointer){}
#endif
    public PayAction OnPay => PatchWorld_MetroOutpost.Callback(this.Pointer);
    public bool CanPay(Player p) => PatchWorld_MetroOutpost.CanPay(this.Pointer, p);
#if MONO
    public bool IsLocked(Player p,out LockIndicator.LockReason reason){reason=LockIndicator.LockReason.NotLocked;return false;}
#else
    public bool IsLocked(Player p, IntPtr reason)
    {
        if (reason == IntPtr.Zero) return true;
        Marshal.WriteInt32(reason, (int)LockIndicator.LockReason.NotLocked); return false;
    }
#endif
}
