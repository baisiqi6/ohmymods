using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Policy = KingdomEnhancedMod.ForeignMercenaryPolicy;
using Codec = KingdomEnhancedMod.ForeignMercenarySync;
using Persistence = KingdomEnhancedMod.ForeignMercenaryPersistence;

namespace KingdomEnhancedMod;

internal sealed class PatchRoles_ForeignMercenaries : IForeignMercenaryBridge
{
    private sealed class Unit
    {
        internal MercRecord Record;
        internal SpriteRenderer View;
        internal float X, Y, StateTime, Distance, AttackAt, HurtAt, ShieldAt, WarcryAt, WarcryUntil, ParryAt, LeisureAt;
        internal Threat? CounterTarget;
        internal MercAnimState State;
        internal bool Left;
        internal int Frame;
    }
    private readonly record struct Threat(Enemy Enemy, Damageable Damageable, float X, float Y);

    private static readonly PatchRoles_ForeignMercenaries Bridge = new();
    private static readonly List<Unit> Units = new();
    private static readonly List<Threat> Enemies = new();
    private static readonly List<Threat> Targets = new();
    private static readonly MercKnockbackTracker KnockbackCooldowns = new();
    private static readonly HashSet<int> _boardedIds = new();
    private static readonly Dictionary<int, Codec.Entity> Remote = new();
    private static readonly Dictionary<int, Unit> Mirrors = new();
    private static readonly List<Codec.Fx> RemoteEffects = new();
    private static Codec.Entity[][] _pages;
    private static uint _revision, _assemblingRevision, _remoteRevision;
    private static Transform _layer;
        private static string _campaign;
    private static int _land = -1, _activeWarcryCount;
    private static bool _registered, _available, _loaded, _wasHost, _clientSnapshotReceived;
    private static float _nextScan, _nextSnapshot, _nextReference, _groundY, _leftWall, _rightWall, _center, _worldMinX, _worldMaxX;
    private static MercSide _nextSide;
    private static bool _hasLeftIntactWall, _hasRightIntactWall;

    internal static bool Enabled => ModConfig.Enabled?.Value == true && ModConfig.ForeignMercenariesEnabled?.Value == true;
    public bool IsAvailable => Enabled && _available && (Persistence.Host || _clientSnapshotReceived);
    public int GetActiveCount(ForeignMercenaryKind kind) => Persistence.Host
        ? Units.Count(u => u.Record.Kind == kind && u.Record.HP > 0)
        : Remote.Values.Count(r => r.Kind == kind && r.HP > 0);
    internal static int CountLive(ForeignMercenaryKind kind)
    {
        bool host = Persistence.Host;
        if (!Enabled || _layer == null || _layer != Managers.Inst?.world?.gameLayer
            || _land != CampaignSaveData.current?.CurrentLand || _wasHost != host
            || (host ? !_loaded : !_clientSnapshotReceived)) return 0;
        return Bridge.GetActiveCount(kind);
    }
    public bool CanRecruit(ForeignMercenaryKind kind, Player player)
        => IsAvailable && Policy.ValidKind(kind) && GetActiveCount(kind) < ForeignMercenaryCatalog.Get(kind).MaxCap
            && player != null && (Persistence.Host || player.hasLocalAuthority)
            && IsSimulationActive(ReadManagers(), ReadTimeScale(), Persistence.Host);

    public bool TryRecruit(ForeignMercenaryKind kind, float worldX, float groundY, Player payer)
    {
        if (!Persistence.Host || !CanRecruit(kind, payer) || !float.IsFinite(worldX) || !float.IsFinite(groundY)) return false;
        var spec = Policy.Combat(kind);
        var side = ChooseSide(kind);
        var row = new MercRecord(_campaign, _land, Persistence.Document.NextId(_campaign), kind, side, spec.HP, spec.Shield);
        float now = Time.time;
        float spawnX = Policy.ClampSpawnX(worldX, _worldMinX, _worldMaxX);
        int rank = Units.Count(u => u.Record.Side == side);
        float anchorX = Anchor(side, rank);
        Unit unit = null;
        try
        {
            unit = Create(row, spawnX, _groundY, now);
            unit.Left = anchorX < spawnX;
            ForeignMercenaryVisuals.Pose(unit.View, kind, unit.Frame, unit.Left, unit.X, unit.Y, Warcry(unit.X, unit.Y, now));
            if (!Persistence.Recruit(row))
            {
                ForeignMercenaryVisuals.Destroy(unit.View);
                return false;
            }
        }
        catch (Exception e)
        {
            if (unit != null) ForeignMercenaryVisuals.Destroy(unit.View);
            Warn(e);
            return false;
        }
        int firstRanged = Policy.IsMeleeKind(kind) ? Units.FindIndex(u => !Policy.IsMeleeKind(u.Record.Kind)) : -1;
        if (firstRanged >= 0) Units.Insert(firstRanged, unit);
        else Units.Add(unit);
        _nextSide = side == MercSide.Left ? MercSide.Right : MercSide.Left;
        _nextSnapshot = 0f;
        try { Emit(MercFx.Recruit, unit, spawnX, _groundY, now); } catch (Exception e) { Warn(e); }
        try { Managers.Inst?.game?.TriggerSave(); } catch (Exception e) { Warn(e); }
        return true;
    }

    private static MercSide ChooseSide(ForeignMercenaryKind kind)
    {
        int left = 0, right = 0, lk = 0, rk = 0;
        foreach (var unit in Units)
        {
            if (unit.Record.Side == MercSide.Left) { left++; if (unit.Record.Kind == kind) lk++; }
            else { right++; if (unit.Record.Kind == kind) rk++; }
        }
        return Policy.PickBalancedSide(lk,rk,left,right,_nextSide);
    }

    internal static void NotifyArrival() => _nextReference = 0f;
    internal static void Board(IEnumerable<MercRecord> carried)
    {
        foreach (var record in carried)
        {
            _boardedIds.Add(record.Id);
            for (int i = Units.Count - 1; i >= 0; i--)
                if (Units[i].Record.Id == record.Id) { ForeignMercenaryVisuals.Destroy(Units[i].View); Units.RemoveAt(i); }
        }
        _available = false;
        _nextSnapshot = 0f;
    }
    private static Unit Create(MercRecord row, float x, float y, float now)
        => new() { Record = row, View = ForeignMercenaryVisuals.Create(row.Kind,_layer,x,y),
            X = x, Y = y, Left = row.Side == MercSide.Left, ShieldAt = now + Policy.ShieldDelay,
            LeisureAt = now + Policy.LeisureInterval(UnityEngine.Random.value) };

    private static float Anchor(MercSide side, int rank)
        => Policy.ComputeAnchorX(_center, side == MercSide.Left ? _leftWall : _rightWall, side, rank);

    internal static void Tick()
    {
        try { TickCore(); }
        catch (Exception e) { _available = false; Warn(e); }
    }
    private static Managers ReadManagers()
    {
#if BIE && !ANDROID
        return FrameWorldContext.Managers;
#else
        return Il2CppFastRead.ManagersInst();
#endif
    }

    private static float ReadTimeScale()
    {
#if BIE && !ANDROID
        return FrameWorldContext.TimeScale;
#else
        return Il2CppFastRead.TimeScale();
#endif
    }

    private static bool IsSimulationActive(Managers managers, float scale, bool host)
    {
        if (managers?.game == null) return false;
#if BIE && !ANDROID
        if (FrameWorldContext.IsSavingGame) return false;
        var state = FrameWorldContext.State;
        bool online = FrameWorldContext.IsOnline;
#elif IL2CPP
        if (Il2CppFastRead.IsSavingGame()) return false;
        var state = Il2CppFastRead.GameState(managers.game);
        bool online = Il2CppFastRead.IsOnline();
#else
        if (IslandSaveData.isSavingGame) return false;
        var state = managers.game.state;
        bool online = NetworkBigBoss.IsOnline;
#endif
        if (state is Game.State.Playing or Game.State.NetworkClientPlaying) return scale > 0f;
#if IL2CPP
        return state == Game.State.Menu && online && (host ? Il2CppFastRead.IsClientPresent() : Il2CppFastRead.HasClientCaughtUp());
#else
        return state == Game.State.Menu && online && (host ? NetworkBigBoss.IsClientPresent : NetworkBigBoss.HasClientCaughtUp);
#endif
    }

    private static void TickCore()
    {
#if BIE6 && !ANDROID
        if (UndergroundLandRuntime.IsCurrentLandUnderground()) return;
#endif
        if (!_registered)
        {
            CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelForeignMercenaries, Receive,
                (_, _) => ResetRemote(), ResetRemote);
            _registered = true;
        }
        if (!Enabled)
        {
            if (_layer != null || _loaded || _available) ClearAll();
            return;
        }
        ForeignMercenaryBridge.Register(Bridge);
#if BIE && !ANDROID
        var managers = FrameWorldContext.Managers;
        var layer = FrameWorldContext.Layer;
        float now = FrameWorldContext.TimeNow, dt = FrameWorldContext.DeltaTime;
#else
        var managers = Il2CppFastRead.ManagersInst();
        var layer = managers?.world?.gameLayer;
        float now = Il2CppFastRead.TimeNow(), dt = Il2CppFastRead.DeltaTime();
#endif
        bool host = Persistence.Host;
        _available = false;
        if (!IsSimulationActive(managers, ReadTimeScale(), host)) return;
        int land = CampaignSaveData.current?.CurrentLand ?? -1;
        var kingdom = managers?.kingdom;
        var ground = World.GroundCollider;
        if (layer == null || kingdom == null || land < 0 || !kingdom.HasBorderLoaded
            || ground == null || !ground.enabled || ground.gameObject.scene.handle != layer.gameObject.scene.handle)
            return;
        if (_layer != layer || _land != land || _wasHost != host)
        {
            ClearAll();
            _layer = layer; _land = land; _wasHost = host;
            ForeignMercenaryBridge.Register(Bridge);
        }
        _center = kingdom.campfirePosition;
        _leftWall = DefenseBorder(kingdom, Side.Left, out _hasLeftIntactWall);
        _rightWall = DefenseBorder(kingdom, Side.Right, out _hasRightIntactWall);
        var bounds = ground.bounds;
        _groundY = bounds.max.y;
        if (!float.IsFinite(_groundY) || !float.IsFinite(_center) || !float.IsFinite(_leftWall) || !float.IsFinite(_rightWall)
            || _leftWall < bounds.min.x || _rightWall > bounds.max.x || _leftWall >= _center || _rightWall <= _center) return;
        float worldMin = bounds.min.x + WorldBoundsCompat.PlayableInset;
        float worldMax = bounds.max.x - WorldBoundsCompat.PlayableInset;
        if (WorldBoundsCompat.TryGetPlayableBounds(out float playableLeft, out float playableRight))
        {
            worldMin = playableLeft;
            worldMax = playableRight;
        }
        _worldMinX = Math.Min(worldMin, _leftWall);
        _worldMaxX = Math.Max(worldMax, _rightWall);
        if (!float.IsFinite(_worldMinX) || !float.IsFinite(_worldMaxX) || _worldMinX > _worldMaxX) return;
        if (!ForeignMercenaryVisuals.Ready)
        {
            if (now < _nextReference) return;
            _nextReference = now + 1f;
            if (!ForeignMercenaryVisuals.Prepare()) return;
        }
        ForeignMercenaryVisuals.Tick(now);
        dt = Mathf.Clamp(dt, 0f, 0.15f);
        if (!host)
        {
            _available = true;
            TickMirrors(dt,now);
            return;
        }
        if (!_loaded)
        {
            _campaign = Persistence.ResolveCampaign();
            if (_campaign == null) return;
            bool arrived = Persistence.Arrive(_campaign, land);
            int left = 0, right = 0;
            foreach (var row in Persistence.Roster(_campaign,land).OrderByDescending(r => Policy.IsMeleeKind(r.Kind)))
            {
                int rank = row.Side == MercSide.Left ? left++ : right++;
                if (!Units.Any(u => u.Record.Id == row.Id)) Units.Add(Create(row,Anchor(row.Side,rank),_groundY,now));
            }
            _loaded = true;
            if (arrived) managers.game.TriggerSave();
        }
        _available = _boardedIds.Count == 0;
        if ((Units.Count > 0 || KnockbackCooldowns.Count > 0) && now >= _nextScan)
        {
            if (Units.Count > 0) Scan(managers);
            KnockbackCooldowns.PruneExpired(now);
            _nextScan = now + 0.12f;
        }
        _activeWarcryCount = 0;
        foreach (var unit in Units)
            if (unit.Record.Kind == ForeignMercenaryKind.EasternGeneral && now < unit.WarcryUntil) _activeWarcryCount++;
        bool daylight = managers.director != null && managers.director.IsDaytime;
        int leftRank = 0, rightRank = 0;
        for (int i = 0; i < Units.Count;)
        {
            var unit = Units[i];
            int rank = unit.Record.Side == MercSide.Left ? leftRank++ : rightRank++;
            if (unit.Record.HP > 0) Simulate(unit,Anchor(unit.Record.Side,rank),daylight,now,dt);
            if (unit.Record.HP == 0)
            {
                ForeignMercenaryVisuals.Destroy(unit.View);
                Units.RemoveAt(i);
            }
            else i++;
        }
        if (now >= _nextSnapshot) { SendSnapshot(now); _nextSnapshot = now + 0.25f; }
    }

    private static float DefenseBorder(Kingdom kingdom, Side side, out bool hasIntactWall)
    {
        hasIntactWall = PatchWorld_BossWallOcclusion.TryGetIntactWallX(kingdom, side, out float wallX);
        return hasIntactWall ? wallX : kingdom.campfirePosition + (float)side * kingdom.minKingdomExtents;
    }

    private static bool Alive(Damageable d)
    {
#if IL2CPP
        return Il2CppFastRead.IsLive(d) && !Il2CppFastRead.DamageableIsDead(d);
#else
        return d != null && !d.isDead;
#endif
    }
    private static Vector3 Position(Component c)
    {
#if IL2CPP
        return Il2CppFastRead.ComponentPosition(c);
#else
        return c.transform.position;
#endif
    }
    private static void Scan(Managers managers)
    {
        Enemies.Clear();
        // AllEnemies exposes the same native set as _enemies; the concrete set has a supported enumerator.
        var all = managers.enemies?._enemies;
        if (all == null) return;
        foreach (var enemy in all)
        {
            if (enemy == null || !enemy.IsThreat || enemy.IsDespawning || enemy.shouldRetreat) continue;
            var damageable = enemy.Damageable;
            if (!Alive(damageable)) continue;
            var position = Position(enemy);
            Enemies.Add(new(enemy,damageable,position.x,position.y));
        }
    }
    private static bool Nearest(Unit u, float range, out Threat target)
    {
        target = default;
        float best = range * range;
        bool found = false;
        foreach (var enemy in Enemies)
        {
            float dx = enemy.X-u.X, dy = enemy.Y-u.Y;
            float d = dx*dx+dy*dy;
            if (d > best || !Alive(enemy.Damageable)) continue;
            target = enemy; best = d; found = true;
        }
        return found;
    }
    private static bool Warcry(float x, float y, float now)
    {
        if (_activeWarcryCount == 0) return false;
        foreach (var u in Units)
            if (u.Record.Kind == ForeignMercenaryKind.EasternGeneral && u.Record.HP > 0 && u.WarcryUntil > now
                && Policy.InRadius(u.X-x,u.Y-y,Policy.WarcryRadius)) return true;
        return false;
    }
    private static void State(Unit unit, MercAnimState state)
    {
        if (unit.State == state) return;
        unit.State = state; unit.StateTime = 0f; unit.Distance = 0f;
    }
    private static void Simulate(Unit u, float anchor, bool daylight, float now, float dt)
    {
        var kind = u.Record.Kind;
        var spec = Policy.Combat(kind);
        u.StateTime += dt;
        bool threatened = Nearest(u, spec.Range + 2f, out var target);
        bool buff = Warcry(u.X,u.Y,now);
        if (Policy.CanRecoverShield(u.Record,threatened,now,u.ShieldAt))
        {
            u.Record = u.Record with { Shield = u.Record.Shield + 1 };
            u.ShieldAt = now + Policy.ShieldInterval;
            Persistence.Update(u.Record);
        }
        if (threatened) u.ShieldAt = Mathf.Max(u.ShieldAt,now+Policy.ShieldDelay);
        bool busy = u.State switch
        {
            MercAnimState.Attack => u.StateTime < 0.8f,
            MercAnimState.Special => u.StateTime < 0.6f,
            MercAnimState.Hit => u.StateTime < 0.2f,
            _ => false
        };
        if (!busy)
        {
            if (u.State == MercAnimState.Special && u.CounterTarget is { } counter)
            {
                u.CounterTarget = null;
                if (Alive(counter.Damageable))
                {
                    var live = Position(counter.Enemy);
                    if (Policy.InRadius(live.x - u.X, live.y - u.Y, spec.Range + 2.5f))
                    {
                        u.Left = live.x < u.X;
                        State(u, MercAnimState.Attack);
                        Strike(u, counter with { X = live.x, Y = live.y }, spec.Damage, DamageSource.Bolt, spec.Push, now);
                    }
                    else State(u, MercAnimState.Alert);
                }
                else State(u, MercAnimState.Alert);
            }
            else if (u.State == MercAnimState.Attack && Policy.UsesReloadSpecial(kind))
                State(u,Policy.PostAttackState(kind));
            else if (threatened && kind == ForeignMercenaryKind.EasternGeneral && now >= u.WarcryAt)
            {
                u.WarcryAt = now + Policy.WarcryCooldown; u.WarcryUntil = now + Policy.WarcryDuration;
                _activeWarcryCount++;
                State(u,MercAnimState.Special);
                Emit(MercFx.Warcry,u,u.X,u.Y,now);
            }
            else if (Nearest(u,spec.Range,out var inRange) && now >= u.AttackAt)
            {
                u.Left = inRange.X < u.X;
                u.AttackAt = now + Policy.AttackInterval(kind,buff);
                State(u,MercAnimState.Attack);
                Attack(u,inRange,spec,now);
            }
            else if (Policy.IsMeleeKind(kind) && threatened && Mathf.Abs(target.X-anchor) <= 4.5f)
            {
                float chaseX = Policy.ClampMeleeChaseX(target.X, u.X, _hasLeftIntactWall, _leftWall, _hasRightIntactWall, _rightWall);
                if (!Policy.InRadius(target.X-u.X,target.Y-u.Y,spec.Range) && Mathf.Abs(chaseX-u.X) > 0.08f)
                    Move(u,chaseX,true,dt);
                else
                {
                    u.Left = target.X < u.X;
                    State(u,MercAnimState.Alert);
                }
            }
            else if (Mathf.Abs(anchor-u.X) > 0.08f)
            {
                float delta = anchor-u.X;
                bool run = threatened || Mathf.Abs(delta)>4f;
                Move(u,anchor,run,dt);
            }
            else if (Policy.GuardState(daylight,threatened) == MercAnimState.Alert) State(u,MercAnimState.Alert);
            else if (u.State == MercAnimState.Leisure && u.StateTime < 0.4f) { }
            else if (now >= u.LeisureAt)
            {
                State(u,MercAnimState.Leisure);
                u.LeisureAt = now + Policy.LeisureInterval(UnityEngine.Random.value);
            }
            else State(u,MercAnimState.Idle);
        }
        u.Y = _groundY;
        u.Frame = Policy.Frame(u.State,u.StateTime,u.Distance);
        ForeignMercenaryVisuals.Pose(u.View,kind,u.Frame,u.Left,u.X,u.Y,Warcry(u.X,u.Y,now));
    }
    private static void Move(Unit u, float destination, bool run, float dt)
    {
        u.Left = destination < u.X;
        State(u,run ? MercAnimState.Run : MercAnimState.Walk);
        float next = Mathf.MoveTowards(u.X,destination,(run ? Policy.RunSpeed : Policy.WalkSpeed)*dt);
        u.Distance += Mathf.Abs(next-u.X); u.X = next;
    }

    private static void NotifyEnemyAttack(Enemy attacker, Vector3 impactPos, float radius, float now, bool meleeAttack)
    {
        if (Units.Count == 0 || !Enabled || !Persistence.Host || attacker == null
            || !Alive(attacker.Damageable) || !IsSimulationActive(ReadManagers(), ReadTimeScale(), true)) return;
        var position = Position(attacker);
        var threat = new Threat(attacker,attacker.Damageable,position.x,position.y);
        foreach (var u in Units)
        {
            if (u.Record.HP <= 0 || now < u.HurtAt || !Policy.InRadius(u.X-impactPos.x,u.Y-impactPos.y,radius)) continue;
            if (Policy.IsBlockedByIntactWall(position.x, u.X, _hasLeftIntactWall, _leftWall, _hasRightIntactWall, _rightWall)) continue;
            u.HurtAt = now + 1.2f;
            bool buff = Warcry(u.X,u.Y,now);
            bool canParry = meleeAttack && now >= u.ParryAt && Policy.InRadius(u.X-position.x,u.Y-position.y,3.2f);
            var hit = Policy.ReceiveHit(u.Record,canParry,buff,UnityEngine.Random.value);
            if (hit.Parried)
            {
                u.ParryAt = now + Policy.ParryCooldown;
                u.AttackAt = now + 1.5f;
                u.Left = threat.X < u.X;
                State(u,MercAnimState.Special);
                Emit(MercFx.Parry,u,threat.X,threat.Y,now);
                Push(u,threat,Policy.ParryKnockback,now);
                u.CounterTarget = threat;
                continue;
            }
            u.Record = hit.Record;
            float shove = (threat.X < u.X ? 0.35f : -0.35f) * (buff ? Policy.WarcryDamageMultiplier : 1f);
            u.X = Policy.ClampShoveX(u.X, shove, _leftWall, _rightWall, _worldMinX, _worldMaxX);
            u.ShieldAt = now + Policy.ShieldDelay;
            Persistence.Update(u.Record);
            if (u.Record.HP == 0) Emit(MercFx.Death,u,u.X,u.Y,now);
            else
            {
                Emit(MercFx.Hit,u,u.X,u.Y,now);
                if (!buff) State(u,MercAnimState.Hit);
            }
        }
    }

    private static void Strike(Unit u, Threat target, int damage, DamageSource source, float push, float now)
    {
        if (!Alive(target.Damageable) || !target.Damageable.IsDamagedBy(source)) return;
        if (CombatDamage.Submit(target.Damageable,damage,u.View.gameObject,source) != CombatDamageResult.Submitted
            || !Alive(target.Damageable) || !(push > 0f)) return;
        Push(u,target,push,now);
    }
    private static bool IsHeavyEnemy(Enemy enemy)
    {
        if (enemy == null) return true;
#if IL2CPP
        var type = enemy._type;
#else
        var type = enemy.Type;
#endif
        return Policy.IsKnockbackImmune(enemy.GetComponent<Boss>() != null, enemy.GetComponent<Crusher>() != null, (int)type);
    }
    private static void Push(Unit u, Threat target, float push, float now)
    {
        if (target.Enemy == null || !Alive(target.Damageable) || !(push > 0f) || !float.IsFinite(push) || !float.IsFinite(now)) return;
        bool heavy = IsHeavyEnemy(target.Enemy);
        if (heavy) return;
        var troll = target.Enemy.GetComponent<Troll>();
        var rb = troll == null ? target.Enemy.GetComponent<Rigidbody2D>() : null;
        if (troll == null && rb == null) return;
        if (!KnockbackCooldowns.TryConsume(target.Enemy.Pointer, heavy, push, now)) return;
        var velocity = new Vector2(target.X >= u.X ? push : -push, 0.5f);
        if (troll != null) troll.OnPush(velocity);
        else rb.AddForce(velocity, ForceMode2D.Impulse);
    }
    private static void Attack(Unit u, Threat target, MercCombatSpec spec, float now)
    {
        switch (u.Record.Kind)
        {
            case ForeignMercenaryKind.SultanCannoneer:
                Strike(u,target,spec.Damage,DamageSource.BoulderFriendly,spec.Push,now);
                foreach (var e in Enemies)
                    if (e.Damageable != target.Damageable && Alive(e.Damageable)
                        && Policy.InRadius(e.X-target.X,e.Y-target.Y,spec.SplashRadius))
                        Strike(u,e,spec.SplashDamage,DamageSource.BoulderFriendly,spec.SplashPush,now);
                Emit(MercFx.Cannon,u,target.X,target.Y,now);
                break;
            case ForeignMercenaryKind.HeavyCrossbow:
                Targets.Clear();
                foreach (var e in Enemies)
                    if (Alive(e.Damageable) && Mathf.Abs(e.Y-target.Y) < 0.8f && Mathf.Abs(e.X-u.X) <= spec.Range
                        && (e.X < u.X) == u.Left) Targets.Add(e);
                Targets.Sort((a,b) => Mathf.Abs(a.X-u.X).CompareTo(Mathf.Abs(b.X-u.X)));
                for (int i = 0; i < Math.Min(spec.Pierce,Targets.Count); i++) Strike(u,Targets[i],spec.Damage,DamageSource.Bolt,spec.Push,now);
                Emit(MercFx.Bolt,u,u.X+(u.Left?-spec.Range:spec.Range),target.Y,now);
                break;
            case ForeignMercenaryKind.EasternGeneral:
                foreach (var e in Enemies)
                    if (Alive(e.Damageable) && (e.X < u.X) == u.Left && Policy.InRadius(e.X-u.X,e.Y-u.Y,spec.SplashRadius))
                        Strike(u,e,spec.Damage,DamageSource.Knight,spec.Push,now);
                break;
            case ForeignMercenaryKind.LineMusketeer:
                Strike(u,target,spec.Damage,DamageSource.Bolt,spec.Push,now);
                Emit(MercFx.Musket,u,target.X,target.Y,now);
                break;
            default:
                Strike(u,target,spec.Damage,DamageSource.Bolt,spec.Push,now);
                break;
        }
    }

    private static void Emit(MercFx kind, Unit u, float x, float y, float now)
    {
        var fx = new Codec.Fx(_land,kind,u.X,u.Y,x,y);
        ForeignMercenaryVisuals.Play(fx,_layer,now);
        Send(Codec.KindFx,Codec.EncodeFx(fx));
    }
    private static void Send(byte kind, byte[] bytes)
    {
        if (bytes == null || !NetworkBigBoss.IsOnline || !NetworkBigBoss.HasClientCaughtUp) return;
        CoopRpcTransport.Enqueue(1,CoopRpcTransport.ChannelForeignMercenaries,kind,bytes);
    }
    private static void SendSnapshot(float now)
    {
        if (!NetworkBigBoss.IsOnline || !NetworkBigBoss.HasClientCaughtUp) return;
        var rows = Units.Select(u => new Codec.Entity(u.Record.Id,u.Record.Kind,u.Record.Side,u.State,(byte)u.Frame,
            u.Left,(byte)u.Record.HP,(byte)u.Record.Shield,Warcry(u.X,u.Y,now),u.X,u.Y)).ToList();
        int pages = Math.Max(1,(rows.Count+Codec.MaxRows-1)/Codec.MaxRows);
        if (++_revision == 0) _revision++;
        for (int page = 0; page < pages; page++)
        {
            int offset = page*Codec.MaxRows;
            Send(Codec.KindSnapshot,Codec.EncodeSnapshot(_land,_revision,page,pages,rows.GetRange(offset,Math.Min(Codec.MaxRows,rows.Count-offset))));
        }
    }
    private static void Receive(int player, int generation, byte kind, ReadOnlySpan<byte> payload)
    {
        if (Persistence.Host || player != 1 || generation == 0 || !Enabled) return;
        if (!CoopRpcTransport.TryGetBindingGeneration(player,out int current) || current != generation) return;
        if (kind == Codec.KindFx && Codec.TryDecodeFx(payload,out var fx) && fx.Land == _land)
        { if (RemoteEffects.Count < 64) RemoteEffects.Add(fx); return; }
        if (kind != Codec.KindSnapshot || !Codec.TryDecodeSnapshot(payload,out int land,out uint revision,out int page,out int pages,out var rows)
            || land != _land || (_remoteRevision != 0 && unchecked((int)(revision-_remoteRevision)) <= 0)) return;
        if (revision != _assemblingRevision)
        {
            if (_assemblingRevision != 0 && unchecked((int)(revision-_assemblingRevision)) <= 0) return;
            _assemblingRevision = revision; _pages = new Codec.Entity[pages][];
        }
        if (_pages == null || _pages.Length != pages) return;
        _pages[page] = rows;
        var complete = new Dictionary<int,Codec.Entity>();
        foreach (var part in _pages)
        {
            if (part == null) return;
            foreach (var row in part) if (!complete.TryAdd(row.Id,row)) { _pages = null; return; }
        }
        Remote.Clear();
        foreach (var pair in complete) Remote.Add(pair.Key,pair.Value);
        _remoteRevision = revision; _pages = null; _clientSnapshotReceived = true;
    }
    private static void TickMirrors(float dt,float now)
    {
        foreach (int id in Mirrors.Keys.ToArray())
            if (!Remote.TryGetValue(id,out var row) || Mirrors[id].Record.Kind != row.Kind)
            { ForeignMercenaryVisuals.Destroy(Mirrors[id].View); Mirrors.Remove(id); }
        foreach (var pair in Remote)
        {
            var r = pair.Value;
            if (!Mirrors.TryGetValue(pair.Key,out var u))
            {
                u = Create(new MercRecord("",_land,r.Id,r.Kind,r.Side,r.HP,r.Shield),r.X,r.Y,now);
                Mirrors.Add(pair.Key,u);
            }
            u.X = Mathf.Lerp(u.X,r.X,Mathf.Clamp01(dt*12f));
            u.Y = Mathf.Lerp(u.Y,r.Y,Mathf.Clamp01(dt*12f));
            u.Record = u.Record with { HP = r.HP, Shield = r.Shield, Side = r.Side };
            ForeignMercenaryVisuals.Pose(u.View,r.Kind,r.Frame,r.FacingLeft,u.X,u.Y,r.Warcry);
        }
        foreach (var fx in RemoteEffects) ForeignMercenaryVisuals.Play(fx,_layer,now);
        RemoteEffects.Clear();
    }
    private static void ResetRemote()
    {
        _clientSnapshotReceived = false;
        Remote.Clear(); RemoteEffects.Clear(); _remoteRevision = _assemblingRevision = 0; _pages = null;
    }
    internal static void ClearAll()
    {
        _available = _loaded = false;
        ForeignMercenaryBridge.Unregister(Bridge);
        foreach (var unit in Units) ForeignMercenaryVisuals.Destroy(unit.View);
        foreach (var unit in Mirrors.Values) ForeignMercenaryVisuals.Destroy(unit.View);
        Units.Clear(); Mirrors.Clear(); Enemies.Clear(); Targets.Clear(); _boardedIds.Clear();
        KnockbackCooldowns.Clear();
        ForeignMercenaryVisuals.ClearAll(); ResetRemote();
        _activeWarcryCount = 0; _land = -1; _layer = null; _campaign = null;
        _nextScan = _nextSnapshot = _nextReference = 0f;
        _worldMinX = _worldMaxX = 0f;
        _hasLeftIntactWall = _hasRightIntactWall = false;
    }
    private static bool _warned;
    internal static void Warn(Exception error)
    {
        if (_warned) return;
        _warned = true;
        Debug.LogWarning("[ForeignMercenaries] " + error);
    }

    [HarmonyPatch(typeof(Damageable),nameof(Damageable.ReceiveDamage),new[] { typeof(int),typeof(GameObject),typeof(DamageSource),typeof(Vector2) })]
    internal static class WarcryDamagePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Damageable __instance, ref int __0, GameObject __1, DamageSource __2, ref Vector2 __3,
            out (Rigidbody2D Body, Vector2 Velocity) __state)
        {
            __state = default;
            if ((_activeWarcryCount == 0 && Units.Count == 0) || !Enabled || !Persistence.Host || __0 <= 0 || __instance == null) return true;
            var go = __instance.gameObject;
            if (go.GetComponent<Enemy>() != null) return true;
            var position = Position(__instance);
            float now = Time.time;
            if (Units.Count > 0 && __1 != null)
            {
                var enemy = __1.GetComponentInParent<Enemy>();
                if (enemy != null && Alive(enemy.Damageable))
                {
                    bool melee = __2 is not (DamageSource.GreedProjectile or DamageSource.Arrow or DamageSource.Bolt);
                    try { NotifyEnemyAttack(enemy,position,2.1f,now,melee); }
                    catch (Exception e) { Warn(e); }
                }
            }
            if (_activeWarcryCount == 0 || (go.GetComponent<Archer>() == null && go.GetComponent<Knight>() == null
                && go.GetComponent<Pikeman>() == null && go.GetComponent<Berserker>() == null && go.GetComponent<Ninja>() == null
                && go.GetComponent<JavelinThrower>() == null) || !Warcry(position.x,position.y,now)) return true;
            int reduced = Policy.ReduceDamage(__0,UnityEngine.Random.value);
            if (reduced <= 0) return false;
            __0 = reduced;
            __3 *= Policy.WarcryDamageMultiplier;
            var body = go.GetComponent<Rigidbody2D>();
            if (body != null) __state = (body, body.linearVelocity);
            return true;
        }

        [HarmonyPostfix]
        private static void Postfix((Rigidbody2D Body, Vector2 Velocity) __state)
        {
            if (__state.Body != null)
                __state.Body.linearVelocity = __state.Velocity + (__state.Body.linearVelocity - __state.Velocity) * Policy.WarcryDamageMultiplier;
        }
    }

    [HarmonyPatch(typeof(Boss),nameof(Boss.OnAnimBashImpact))]
    internal static class BossBashPatch
    {
        [HarmonyPostfix]
        public static void Postfix(Boss __instance)
        {
            if (Units.Count == 0 || !Enabled || !Persistence.Host || __instance == null) return;
            try { NotifyEnemyAttack(__instance,__instance.transform.TransformPoint(__instance.hitBox.center),2.8f,Time.time,meleeAttack: true); }
            catch (Exception e) { Warn(e); }
        }
    }
}
