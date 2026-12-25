#if !GIANTIFICATION_CORE_ONLY
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
#if IL2CPP
using Il2CppInterop.Runtime.InteropTypes.Arrays;
#endif

namespace KingdomEnhancedMod;

internal static class GiantificationRuntime
{
    private sealed class Unit
    {
        internal readonly GameObject Root;
        internal readonly GiantKind Kind;
        internal readonly Damageable Health;
        internal EliteStats Stats;

        internal Unit(GameObject root, GiantKind kind)
        {
            Root = root;
            Kind = kind;
            Health = root.GetComponent<Damageable>();
        }
    }

    private abstract class EliteStats
    {
        internal abstract void Activate(bool promote);
        internal abstract void Restore(bool onRecycle);
    }

    private sealed class BerserkerStats : EliteStats
    {
        private readonly Berserker _unit;
        private readonly Character _character;
        private readonly Damageable _health;
        private readonly Rect _hit, _leap;
        private readonly int _targets, _initialHp;
        private readonly float _pushRange;
#if !ANDROID
        private readonly float _mass;
#endif
        private readonly Vector2 _pushForce;
        private readonly FloatRange _bump;
        private readonly Rigidbody2D _body;
        private float? _resistanceFrom;

        internal BerserkerStats(Berserker unit, Damageable health)
        {
            _unit = unit;
            _character = unit.GetComponent<Character>();
            _health = health;
            _body = unit.rigidbody2d;
            _hit = unit.hitBox;
            _leap = unit.leapHitBox;
            _targets = unit.maxNumHitEnemys;
            _pushRange = unit.leapPushRange;
            _pushForce = unit.leapPushForce;
            _initialHp = health.initialHitPoints;
#if !ANDROID
            _mass = _body.mass;
#endif
            _bump = _character.originalBumpForce;
        }

        internal override void Activate(bool promote)
        {
            _unit.hitBox = Widen(_hit, 1.55f);
            _unit.leapHitBox = Widen(_leap, 1.65f);
            _unit.maxNumHitEnemys = Math.Max(_targets, 8);
            _unit.leapPushRange = _pushRange * 1.65f;
            _unit.leapPushForce = _pushForce * 1.7f;
#if !ANDROID
            _body.mass = _mass * 3.5f;
#endif
            if (_character.bumpForce.max != 0f) MaintainBump();
            _health.initialHitPoints = Math.Max(1, _initialHp * 2);
            if (promote) _health.hitPoints = Math.Min(_health.initialHitPoints, _health.hitPoints + _initialHp);
        }

        internal void BeginResistance() => _resistanceFrom = _body.linearVelocity.x;

        internal void ResistImpulse(bool complete)
        {
            if (_resistanceFrom is not float before) return;
            var velocity = _body.linearVelocity;
            velocity.x = GiantificationPolicy.ResistHorizontalImpulse(before, velocity.x);
            _body.linearVelocity = velocity;
            _resistanceFrom = complete ? null : velocity.x;
        }

        internal void MaintainBump() => _character.SetBumpForce(new FloatRange(_bump.min * 0.3f, _bump.max * 0.3f));

        internal override void Restore(bool onRecycle)
        {
            _unit.hitBox = _hit;
            _unit.leapHitBox = _leap;
            _unit.maxNumHitEnemys = _targets;
            _unit.leapPushRange = _pushRange;
            _unit.leapPushForce = _pushForce;
#if !ANDROID
            _body.mass = _mass;
#endif
            _resistanceFrom = null;
            _character.SetBumpForce(_bump);
            _health.initialHitPoints = _initialHp;
            _health.hitPoints = Math.Min(_health.hitPoints, _initialHp);
        }
    }

    private sealed class KnightStats : EliteStats
    {
        internal readonly Knight Knight;
        private readonly Wallet _wallet;
        private readonly Scanner _scanner;
        private readonly float _scan;
        private float _slash;
        private Rect _hit;
        private readonly int _damage, _portalDamage;
        private readonly int _capacity, _taxes;
        private readonly bool _grab;
        private float _appliedSlash;
        private Rect _appliedHit;
        private bool _wroteGrab, _scannerBoosted;
        private readonly HashSet<int> _chargeHits = new();
        private float _nextChargeScan;

        internal KnightStats(Knight knight, KnightStats retired)
        {
            Knight = knight;
            _wallet = knight._originalWallet;
            _scanner = knight._enemyScanner;
            _scan = _scanner?.range ?? 0f;
            _capacity = retired?._capacity ?? _wallet.TotalCapacity;
            _taxes = retired?._taxes ?? _wallet.payTaxesAbove;
            _grab = _wallet.CanGrabCoins;
            _slash = _appliedSlash = knight._slashRange;
            _hit = _appliedHit = knight._hitBox;
            _damage = knight._attackDamage;
            _portalDamage = knight._portalDamage;
        }

        internal override void Activate(bool promote)
        {
            Knight._attackDamage = _damage * 2;
            Knight._portalDamage = _portalDamage * 2;
            Maintain();
        }

        private int BaselineCapacity() => Knight.statueBuffActive ? Math.Max(_capacity, Knight._statueBuffMaxCoins) : _capacity;
        private int BaselineTaxes() => Knight.statueBuffActive ? Knight._statueBuffMaxCoins : _taxes;

        internal bool HasOverflow => _wallet.Coins > BaselineCapacity();

        internal bool RestoreWallet(bool onRecycle)
        {
            int baseline = BaselineCapacity();
            var target = GiantificationPolicy.KnightWallet(_capacity, baseline, BaselineTaxes(), _wallet.Coins,
                active: false, onRecycle: onRecycle);
            if (_wallet.payTaxesAbove != target.Taxes) _wallet.payTaxesAbove = target.Taxes;
            if (_wallet.TotalCapacity != target.Capacity) _wallet.TotalCapacity = target.Capacity;
            return onRecycle || target.Capacity == baseline;
        }

        internal void Maintain()
        {
            // The normal style reconciler may replace its own range during a live configuration change.
            if (Knight._slashRange != _appliedSlash) _slash = Knight._slashRange;
            if (!Knight._hitBox.Equals(_appliedHit)) _hit = Knight._hitBox;
            _appliedSlash = _slash * 1.5f;
            _appliedHit = Widen(_hit, 1.5f, forwardOnly: true);
            if (Knight._slashRange != _appliedSlash) Knight._slashRange = _appliedSlash;
            if (!Knight._hitBox.Equals(_appliedHit)) Knight._hitBox = _appliedHit;
            if (_scanner != null && _scanner.range < _appliedSlash)
            {
                _scanner.range = _appliedSlash;
                _scannerBoosted = true;
            }

            var targetWallet = GiantificationPolicy.KnightWallet(_capacity, BaselineCapacity(), BaselineTaxes(),
                _wallet.Coins, active: true);
            if (_wallet.payTaxesAbove != targetWallet.Taxes) _wallet.payTaxesAbove = targetWallet.Taxes;
            if (_wallet.TotalCapacity != targetWallet.Capacity) _wallet.TotalCapacity = targetWallet.Capacity;
            if (!_wallet.CanGrabCoins && _wallet.Coins < targetWallet.Capacity)
            {
                _wallet.CanGrabCoins = true;
                _wroteGrab = true;
            }

            if (!Knight.isCharging)
            {
                _chargeHits.Clear();
                _nextChargeScan = 0f;
                return;
            }
            if (Time.time < _nextChargeScan) return;
            _nextChargeScan = Time.time + 0.12f;
            Vector2 origin = Knight.transform.position;
            float end = origin.x + Mathf.Sign(Knight.transform.localScale.x) * _appliedSlash;
            var a = new Vector2(Mathf.Min(origin.x, end), origin.y);
            var b = new Vector2(Mathf.Max(origin.x, end), origin.y + 1f);
#if MONO
            ChargeBuffer ??= new Collider2D[64];
#else
            ChargeBuffer ??= new Il2CppReferenceArray<Collider2D>(64L);
#endif
            int count = Physics2D.OverlapArea(a, b, Util.GetContactFilter(Knight.sharedEnemiesLayer), ChargeBuffer);
            for (int i = 0; i < count; i++)
            {
                var target = ChargeBuffer[i]?.GetComponentInParent<Damageable>();
                if (target != null && _chargeHits.Add(target.GetInstanceID())) Push(Knight.gameObject, target.gameObject, 8f);
            }
        }

        internal override void Restore(bool onRecycle)
        {
            if (Knight._slashRange == _appliedSlash) Knight._slashRange = _slash;
            if (Knight._hitBox.Equals(_appliedHit)) Knight._hitBox = _hit;
            if (_scannerBoosted && _scanner != null)
            {
                _scanner.range = _scan;
                _scannerBoosted = false;
            }
            Knight._attackDamage = _damage;
            Knight._portalDamage = _portalDamage;
            RestoreWallet(onRecycle);
            if (_wroteGrab) _wallet.CanGrabCoins = _grab && _wallet.Coins < _wallet.TotalCapacity;
        }
    }

#if KTC_GAME_248 || KTC_GAME_250
    private sealed class JavelinStats : EliteStats
    {
        private readonly JavelinThrower _unit;
        private readonly Scanner _scanner;
        private readonly float _shoot, _scan, _melee;
        private readonly int _damage, _targets;
        private readonly Rect _hit;

        internal JavelinStats(JavelinThrower unit)
        {
            _unit = unit;
            _scanner = unit._enemyScanner;
            _shoot = unit.shootRange;
            _scan = _scanner?.range ?? 0f;
            _melee = unit._meleeAttackRange;
            _damage = unit._meleeDamage;
            _targets = unit._meleeMaxHitsPerAttack;
            _hit = unit._hitBox;
        }

        internal override void Activate(bool promote)
        {
            _unit.shootRange = _shoot * 1.5f;
            if (_scanner != null) _scanner.range = Math.Max(_scan, _unit.shootRange + 4f);
            _unit._meleeAttackRange = _melee * 1.5f;
            _unit._meleeDamage = _damage * 2;
            _unit._meleeMaxHitsPerAttack = Math.Max(_targets, 6);
            _unit._hitBox = Widen(_hit, 1.5f, forwardOnly: true);
        }

        internal override void Restore(bool onRecycle)
        {
            _unit.shootRange = _shoot;
            if (_scanner != null) _scanner.range = _scan;
            _unit._meleeAttackRange = _melee;
            _unit._meleeDamage = _damage;
            _unit._meleeMaxHitsPerAttack = _targets;
            _unit._hitBox = _hit;
        }
    }

    private sealed class Projectile
    {
        internal readonly Arrow Arrow;
        internal readonly int BaseDamage;
        internal readonly GiantJavelinArrowTracker Tracker = new();
        internal readonly List<Collider2D> PassedColliders = new();
        internal Vector2 IncomingVelocity;

        internal Projectile(Arrow arrow)
        {
            Arrow = arrow;
            BaseDamage = arrow.hitDamage;
        }

        internal void Restore()
        {
            if (Arrow == null) return;
            Arrow.hitDamage = BaseDamage;
            var ownCollider = Arrow._collider;
            if (ownCollider == null) return;
            foreach (var collider in PassedColliders)
                if (collider != null) Physics2D.IgnoreCollision(ownCollider, collider, false);
            PassedColliders.Clear();
        }
    }
    private static readonly Dictionary<int, Projectile> Projectiles = new();
    [ThreadStatic] private static GameObject _firingGiant;
#endif

    private static readonly Dictionary<int, Unit> Units = new();
    private static readonly Dictionary<int, KnightStats> RetiredWallets = new();
    [ThreadStatic] private static Character _promotingBerserker;
    private static readonly Dictionary<short, GameObject> Mirrors = new();
    private static readonly HashSet<short> SnapshotIds = new();
    private static readonly HashSet<int> RecycledMirrors = new();
    private static readonly List<short> RemovedMirrors = new();
    private static readonly List<int> Removed = new();
    private static readonly GiantificationSnapshot.Receiver Receiver = new();
    private static readonly List<GiantificationSnapshot.Entry> NetworkEntries = new();
    private static GiantificationSnapshot.Snapshot _remote;
    private static byte[][] _outgoing;
    private static int _page, _generation;
    private static int _localLand = -1;
    private static float _nextSend, _nextMirror, _nextReconcile;
    private static Transform _layer;
    private static uint _sequence;
    private static bool _registered, _wasClient;

    private const byte SnapshotPacket = 1, ClientPayRequest = 2, HostPayResult = 3,
        ClientPayArm = 4, HostPayArmResult = 5;
    private const int TransportOwner = 0;
#if MONO
    private static Collider2D[] ChargeBuffer;
#else
    private static Il2CppReferenceArray<Collider2D> ChargeBuffer;
#endif

    internal static bool HasWorldAuth => NetworkBigBoss.Instance == null || NetworkBigBoss.HasWorldAuth;
    internal static bool IsClient => NetworkBigBoss.Instance != null && NetworkBigBoss.IsOnline && !NetworkBigBoss.HasWorldAuth;
    internal static bool ActiveEnabled => IsClient ? _remote?.State.Enabled == true
        : ModConfig.Enabled?.Value == true && ModConfig.GiantificationEnabled?.Value == true
            && GlobalSaveData.loaded?.currentChallenge == 0;
    internal static float ActiveScale => IsClient ? _remote?.State.Scale ?? GiantificationPolicy.DefaultScale
        : GiantificationPolicy.SanitizeScale(ModConfig.GiantificationScale?.Value ?? GiantificationPolicy.DefaultScale);
    internal static GiantificationSnapshot.State? RemoteState => _remote?.State;

    internal static void Initialize()
    {
        if (_registered) return;
        CoopRpcTransport.RegisterChannel(CoopRpcTransport.ChannelGiantification, Receive,
            (player, generation) => { if (player == TransportOwner && generation == _generation) ResetNetwork(); }, ResetNetwork);
        EntityUpdateDispatch.ExternalKnightUpdatePostfix += MaintainKnight;
        _registered = true;
#if ANDROID
        ModConfig.SetGiantificationCallback(OnSettingsChanged);
#endif
    }

    internal static void OnSettingsChanged()
    {
        if (IsClient) return;
        if (!ActiveEnabled)
        {
            foreach (var pair in Units) Restore(pair.Key, pair.Value);
            ClearProjectiles();
            GiantificationVisuals.Clear();
            GiantificationShrine.Clear();
        }
        else
        {
            _nextReconcile = 0f;
            GiantificationVisuals.SyncLate();
        }
        NotifyHostDirty();
    }

    internal static void NotifyHostDirty() => _nextSend = 0f;

    internal static bool HasIdentity(GameObject root, out GiantKind kind)
    {
        if (root != null && Units.TryGetValue(root.GetInstanceID(), out var unit))
        {
            kind = unit.Kind;
            return true;
        }
        kind = default;
        return false;
    }

    internal static bool IsUnitKind(GameObject root, GiantKind kind, bool authoritative)
    {
        if (root == null || !root.activeInHierarchy) return false;
        switch (kind)
        {
            case GiantKind.Berserker:
                return root.GetComponent<Berserker>() != null;
            case GiantKind.Knight:
                var knight = root.GetComponent<Knight>();
                return knight != null && knight.CompareTag("Knight") && !knight._needsArmor
                    && (!authoritative || PatchRoles_KnightStyle.TryGetResolvedStyleIndex(knight, out int style) && style == 0);
#if KTC_GAME_248 || KTC_GAME_250
            case GiantKind.Javelin:
                return root.GetComponent<JavelinThrower>() != null;
            case GiantKind.Projectile:
                var arrow = root.GetComponent<Arrow>();
                return arrow != null && arrow._droppableTool != null;
#endif
            default:
                return false;
        }
    }

    internal static bool Alive(GameObject root)
    {
        var health = root != null ? root.GetComponent<Damageable>() : null;
        return health != null && !health.isDead && (!health.useHitPoints || health.hitPoints > 0);
    }

    internal static bool Enroll(GameObject root, GiantKind kind, bool promote)
    {
        if (!NetworkBigBoss.HasWorldAuth || !IsUnitKind(root, kind, true) || !Alive(root)) return false;
        var unit = new Unit(root, kind);
        int id = root.GetInstanceID();
        if (Units.ContainsKey(id)) return false;
        if (ActiveEnabled)
        {
            if (!Apply(unit, promote)) return false;
        }
        else if (kind == GiantKind.Berserker)
            unit.Health.hitPoints = Math.Min(unit.Health.hitPoints, unit.Health.initialHitPoints);
        Units.Add(id, unit);
        NotifyHostDirty();
        return true;
    }

    private static bool Apply(Unit unit, bool promote = false)
    {
        if (unit.Stats != null) return true;
        var root = unit.Root;
        if (!GiantificationVisuals.Attach(root, root.GetComponent<SpriteRenderer>())) return false;
        int id = root.GetInstanceID();
        EliteStats stats = null;
        try
        {
            RetiredWallets.TryGetValue(id, out var retired);
            stats = unit.Kind switch
            {
                GiantKind.Berserker => new BerserkerStats(root.GetComponent<Berserker>(), unit.Health),
                GiantKind.Knight => new KnightStats(root.GetComponent<Knight>(), retired),
#if KTC_GAME_248 || KTC_GAME_250
                GiantKind.Javelin => new JavelinStats(root.GetComponent<JavelinThrower>()),
#endif
                _ => throw new InvalidOperationException("Unsupported elite unit")
            };
            stats.Activate(promote);
            unit.Stats = stats;
            RetiredWallets.Remove(id);
            return true;
        }
        catch (Exception error)
        {
            try { stats?.Restore(onRecycle: false); }
            catch (Exception rollbackError) { GiantificationPersistence.Warn(rollbackError); }
            finally { GiantificationVisuals.Detach(id); }
            GiantificationPersistence.Warn(error);
            return false;
        }
    }

    private static Rect Widen(Rect rect, float factor, bool forwardOnly = false)
        => Rect.MinMaxRect(forwardOnly ? rect.xMin : Math.Min(rect.xMin, rect.xMin * factor), rect.yMin,
            Math.Max(rect.xMax, rect.xMax * factor),
            rect.yMax > 0f ? Math.Max(rect.yMax, rect.yMax * Math.Min(factor, 1.3f)) : rect.yMax);

    private static void Restore(int id, Unit unit, bool onRecycle = false)
    {
        if (unit.Root != null && unit.Stats is { } stats)
        {
            stats.Restore(onRecycle);
            if (!onRecycle && stats is KnightStats knight && knight.HasOverflow)
                RetiredWallets[id] = knight;
        }
        unit.Stats = null;
        GiantificationVisuals.Detach(id);
    }

    private static void MaintainKnight(Knight knight)
    {
        if ((Units.Count == 0 && RetiredWallets.Count == 0) || knight == null) return;
        var root = knight.gameObject;
        if (Stats(root) is KnightStats stats) stats.Maintain();
        else if (RetiredWallets.TryGetValue(root.GetInstanceID(), out var retired) && retired.RestoreWallet(onRecycle: false))
            RetiredWallets.Remove(root.GetInstanceID());
    }

    private static void Forget(GameObject root)
    {
        if (root == null) return;
        int id = root.GetInstanceID();
        if (RetiredWallets.Remove(id, out var retired)) retired.RestoreWallet(onRecycle: true);
        if (Units.Remove(id, out var unit))
        {
            Restore(id, unit, onRecycle: true);
            NotifyHostDirty();
        }
        else GiantificationVisuals.Detach(id);
        if (IsClient && Mirrors.Count != 0) RecycledMirrors.Add(id);
        GiantificationPersistence.ForgetPending(id);
    }

    private static EliteStats Stats(GameObject root) => Units.Count != 0 && root != null && Units.TryGetValue(root.GetInstanceID(), out var unit)
        ? unit.Stats : null;

    internal static void Tick()
    {
        var managers = Managers.Inst;
        var layer = managers?.world?.gameLayer;
        var game = managers?.game;
        if (layer == null || game == null) return;
        bool client = IsClient;
        int land = game.currentLand;
        if (_layer != layer || _localLand != land || _wasClient != client)
        {
            ResetNetwork();
            _layer = layer;
            _localLand = land;
            _wasClient = client;
            _nextReconcile = 0f;
        }

        float now = Time.unscaledTime;
        if (client)
        {
            GiantificationShrine.TickClientPurchase(now);
            if (now >= _nextMirror)
            {
                _nextMirror = now + 0.1f;
                ReconcileMirrors();
            }
            return;
        }

        if (now >= _nextReconcile)
        {
            _nextReconcile = now + 0.2f;
            if (ArtefactOrbitRuntime.IsPlaying(game.state)) GiantificationPersistence.RestoreLoaded();
            Removed.Clear();
            bool active = ActiveEnabled;
            foreach (var pair in Units)
            {
                var unit = pair.Value;
                if (!Alive(unit.Root) || !IsUnitKind(unit.Root, unit.Kind, false) || !unit.Root.transform.IsChildOf(layer)
                    || unit.Kind == GiantKind.Knight
                        && PatchRoles_KnightStyle.TryGetResolvedStyleIndex(unit.Root.GetComponent<Knight>(), out int style) && style != 0)
                    Removed.Add(pair.Key);
                else if (active) Apply(unit);
                else if (unit.Stats != null) Restore(pair.Key, unit);
            }
            foreach (int id in Removed)
                if (Units.Remove(id, out var unit))
                    Restore(id, unit, onRecycle: unit.Root == null || !unit.Root.activeInHierarchy || !Alive(unit.Root));
#if KTC_GAME_248 || KTC_GAME_250
            Removed.Clear();
            foreach (var pair in Projectiles)
                if (pair.Value.Arrow == null || !pair.Value.Arrow.gameObject.activeInHierarchy) Removed.Add(pair.Key);
            foreach (int id in Removed) ReleaseProjectile(id);
#endif
        }

        if (NetworkBigBoss.Instance != null && NetworkBigBoss.IsOnline && NetworkBigBoss.IsClientPresent && NetworkBigBoss.HasClientCaughtUp
            && CoopRpcTransport.TryGetBindingGeneration(TransportOwner, out _generation))
            SendSnapshot(now);
    }

    internal static void Clear(string reason)
    {
        ResetNetwork();
        bool unloading = reason == "prepare-unload";
        foreach (var pair in Units) Restore(pair.Key, pair.Value, onRecycle: unloading);
        Units.Clear();
        if (unloading)
        {
            foreach (var retired in RetiredWallets.Values)
                if (retired.Knight != null) retired.RestoreWallet(onRecycle: true);
            RetiredWallets.Clear();
        }
        ClearProjectiles();
        GiantificationVisuals.Clear();
        GiantificationShrine.Clear();
        GiantificationPersistence.ClearPending();
        _layer = null;
        _localLand = -1;
    }

    private static void ClearProjectiles()
    {
#if KTC_GAME_248 || KTC_GAME_250
        Removed.Clear();
        Removed.AddRange(Projectiles.Keys);
        foreach (int id in Removed) ReleaseProjectile(id);
        Removed.Clear();
#endif
    }

    private static void ResetNetwork()
    {
        Receiver.Reset();
        foreach (var mirror in Mirrors.Values)
            if (mirror != null) GiantificationVisuals.Detach(mirror.GetInstanceID());
        Mirrors.Clear();
        RecycledMirrors.Clear();
        _remote = null;
        _outgoing = null;
        _nextSend = _nextMirror = 0f;
        _generation = 0;
        GiantificationShrine.ResetNetwork();
    }

    private static void SendSnapshot(float now)
    {
        if (_outgoing == null)
        {
            if (now < _nextSend) return;
            bool enabled = ActiveEnabled;
            var shrine = GiantificationShrine.HostState(_localLand, enabled, ActiveScale);
            NetworkEntries.Clear();
            var postbox = NetworkPostbox.Instance;
            if (enabled && postbox != null)
            {
                foreach (var unit in Units.Values)
                    if (unit.Stats != null) AddNetworkEntry(postbox, unit.Root, unit.Kind);
#if KTC_GAME_248 || KTC_GAME_250
                foreach (var projectile in Projectiles.Values)
                    if (projectile.Arrow != null) AddNetworkEntry(postbox, projectile.Arrow.gameObject, GiantKind.Projectile);
#endif
            }
            if (++_sequence == 0) ++_sequence;
            _outgoing = GiantificationSnapshot.Encode(_sequence, shrine, NetworkEntries);
            _page = 0;
            _nextSend = now + 0.4f;
        }

        for (int i = 0; i < 4 && _page < _outgoing.Length; i++)
        {
            if (!Send(SnapshotPacket, _outgoing[_page])) return;
            _page++;
        }
        if (_page == _outgoing.Length) _outgoing = null;
    }

    private static void AddNetworkEntry(NetworkPostbox postbox, GameObject root, GiantKind kind)
    {
        if (root == null || !root.activeInHierarchy) return;
        var header = postbox.GetHeaderFromDynamicObject(root, true);
        if (header != null && header.HeaderType == CRPCType.Dynamic && header.NetID > 0 && header.referencedGO == root)
            NetworkEntries.Add(new GiantificationSnapshot.Entry(header.NetID, kind));
    }

    private static void ReconcileMirrors()
    {
        SnapshotIds.Clear();
        var postbox = NetworkPostbox.Instance;
        if (_remote != null && _remote.State.Enabled && postbox != null)
        {
            foreach (var entry in _remote.Entries)
            {
                var root = postbox.GetObjectFromID(entry.NetId, CRPCType.Dynamic);
                if (root == null || RecycledMirrors.Contains(root.GetInstanceID()) || !root.transform.IsChildOf(_layer)
                    || !IsUnitKind(root, entry.Kind, false)
                    || entry.Kind != GiantKind.Projectile && !Alive(root)) continue;
                if (Mirrors.TryGetValue(entry.NetId, out var old) && old != null && old != root)
                    GiantificationVisuals.Detach(old.GetInstanceID());
                if (!GiantificationVisuals.Attach(root, root.GetComponent<SpriteRenderer>())) continue;
                Mirrors[entry.NetId] = root;
                SnapshotIds.Add(entry.NetId);
            }
        }

        RemovedMirrors.Clear();
        foreach (var pair in Mirrors)
            if (!SnapshotIds.Contains(pair.Key)) RemovedMirrors.Add(pair.Key);
        foreach (short id in RemovedMirrors)
        {
            var old = Mirrors[id];
            if (old != null) GiantificationVisuals.Detach(old.GetInstanceID());
            Mirrors.Remove(id);
        }
    }

    private static bool Send(byte kind, ReadOnlySpan<byte> bytes)
        => CoopRpcTransport.Enqueue(TransportOwner, CoopRpcTransport.ChannelGiantification, kind, bytes);

    internal static bool TrySendPurchase(uint request, int land, GiantKind slot, int price, bool arm = false)
    {
        Span<byte> bytes = stackalloc byte[10];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, request);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.Slice(4), land);
        bytes[8] = (byte)slot;
        bytes[9] = (byte)price;
        return Send(arm ? ClientPayArm : ClientPayRequest, bytes);
    }

    private static void Receive(int owner, int generation, byte kind, ReadOnlySpan<byte> payload)
    {
        if (owner != TransportOwner || _layer == null
            || !CoopRpcTransport.TryGetBindingGeneration(owner, out int current) || generation != current) return;
        _generation = generation;
        if (IsClient)
        {
            if (kind == SnapshotPacket && Receiver.Receive(payload, out var incoming)
                && incoming.State.Land == _localLand && incoming.State.Biome == CampaignSaveData.current?.BiomeIndex)
            {
                _remote = incoming;
                GiantificationShrine.ObservePurchase(incoming.State);
                RecycledMirrors.Clear();
                ReconcileMirrors();
            }
            else if (payload.Length == 9 && payload[8] <= 1)
            {
                uint id = BinaryPrimitives.ReadUInt32LittleEndian(payload);
                int resultLand = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(4));
                if (kind == HostPayResult) GiantificationShrine.SettleClient(id, resultLand, payload[8] != 0);
                else if (kind == HostPayArmResult) GiantificationShrine.AuthorizeClient(id, resultLand, payload[8] != 0);
            }
            return;
        }

        if (!NetworkBigBoss.HasWorldAuth || kind is not (ClientPayRequest or ClientPayArm) || payload.Length != 10) return;
        uint request = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        int land = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(4));
        if (request == 0 || payload[8] >= ColossusShrineArtContract.SlotCount) return;
        bool approved = kind == ClientPayArm
            ? GiantificationShrine.HostArm(generation, request, land, (GiantKind)payload[8], payload[9])
            : GiantificationShrine.HostPurchase(generation, request, land, (GiantKind)payload[8], payload[9]);
        Span<byte> result = stackalloc byte[9];
        payload.Slice(0, 8).CopyTo(result);
        result[8] = approved ? (byte)1 : (byte)0;
        Send(kind == ClientPayArm ? HostPayArmResult : HostPayResult, result);
    }

    private static void PlayCombatFx(GameObject root, PixelFxKind kind, float scale, float offsetY)
    {
        var renderer = root.GetComponent<SpriteRenderer>();
        if (renderer == null) return;
        var position = root.transform.position + new Vector3(0f, offsetY, -0.01f);
        PixelFxPlayer.Play(kind, PixelFxChannel.Teleport, position, root.transform.localScale.x < 0f,
            renderer.sortingLayerID, renderer.sortingOrder + 1, root.layer, renderer, scale: scale);
    }

    private static void Push(GameObject from, GameObject target, float force)
    {
        if (target.layer != LayerMask.NameToLayer("Enemies")) return;
        var pushable = target.GetComponent<IPushable>();
        if (pushable != null) pushable.OnPush(new Vector2(Mathf.Sign(from.transform.localScale.x) * force, 1f));
    }

    [HarmonyPatch]
    internal static class LifecycleHooks
    {
        [HarmonyPatch(typeof(Managers), nameof(Managers.PrepareUnload))]
        [HarmonyPrefix]
        private static void Unload() => Clear("prepare-unload");

        [HarmonyPatch(typeof(Character), nameof(Character.Demote))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Demote(Character __instance) => Forget(__instance.gameObject);

        [HarmonyPatch(typeof(Character), nameof(Character.Promote), new[] { typeof(string), typeof(IUnitController) })]
        [HarmonyPrefix]
        private static void BeginPromotion(Character __instance, string __0, out Character __state)
        {
            __state = _promotingBerserker;
            _promotingBerserker = __0 == "BerserkerLeader"
                && HasIdentity(__instance.gameObject, out var kind) && kind == GiantKind.Berserker ? __instance : null;
        }

        [HarmonyPatch(typeof(Character), nameof(Character.Promote), new[] { typeof(string), typeof(IUnitController) })]
        [HarmonyPostfix]
        private static void FinishPromotion(Character __instance, Character __result)
        {
            if (_promotingBerserker != __instance || __result == null) return;
            if (!Enroll(__result.gameObject, GiantKind.Berserker, promote: true))
                GiantificationPersistence.QueuePromotedBerserker(__result.gameObject);
        }

        [HarmonyPatch(typeof(Character), nameof(Character.Promote), new[] { typeof(string), typeof(IUnitController) })]
        [HarmonyFinalizer]
        private static Exception EndPromotion(Character __state, Exception __exception)
        {
            _promotingBerserker = __state;
            return __exception;
        }

        [HarmonyPatch(typeof(Berserker), "OnDisable")]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void BerserkerDisabled(Berserker __instance) => Forget(__instance.gameObject);

        [HarmonyPatch(typeof(Knight), "OnDisable")]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void KnightDisabled(Knight __instance)
        {
            // Clients disable the role Behaviour while leaving the replicated object and renderer active.
            if (!IsClient || !__instance.gameObject.activeInHierarchy) Forget(__instance.gameObject);
        }

#if KTC_GAME_248 || KTC_GAME_250
        [HarmonyPatch(typeof(JavelinThrower), "OnDisable")]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void JavelinDisabled(JavelinThrower __instance)
        {
            if (!IsClient || !__instance.gameObject.activeInHierarchy) Forget(__instance.gameObject);
        }
#endif
    }

    [HarmonyPatch]
    internal static class CombatHooks
    {
        [HarmonyPatch(typeof(Damageable), nameof(Damageable.ReceiveDamage),
            new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) })]
        [HarmonyPrefix]
        private static bool BeforeDamage(Damageable __instance, ref int __0, GameObject __1, DamageSource __2)
        {
            if (Units.Count == 0 || !NetworkBigBoss.HasWorldAuth || __0 <= 0 || __instance.isDead || __instance.invulnerable
                || !__instance.IsDamagedBy(__2)) return true;
            var root = __instance.gameObject;
            switch (Stats(root))
            {
                case BerserkerStats berserker:
                    berserker.BeginResistance();
                    __0 = GiantificationPolicy.ReduceDamage(__0);
                    break;
                case KnightStats _:
                    if (UnityEngine.Random.value < 0.35f)
                    {
                        PlayCombatFx(root, PixelFxKind.ShieldBlock, 1.3f, 0.5f);
                        return false;
                    }
                    __0 = GiantificationPolicy.ReduceDamage(__0);
                    break;
            }
            return true;
        }

        [HarmonyPatch(typeof(Damageable), nameof(Damageable.ReceiveDamage),
            new[] { typeof(int), typeof(GameObject), typeof(DamageSource), typeof(Vector2) })]
        [HarmonyPostfix]
        private static void AfterDamage(Damageable __instance, int __0, GameObject __1, DamageSource __2)
        {
            if (Units.Count == 0 || !NetworkBigBoss.HasWorldAuth || __instance == null) return;
            if (__instance.isDead) Forget(__instance.gameObject);
            else if (Stats(__instance.gameObject) is BerserkerStats berserker)
                berserker.ResistImpulse(complete: true);
            if (__2 == DamageSource.Knight && __0 > 0 && __1 != null && Stats(__1) is KnightStats
                && __instance.gameObject.activeInHierarchy && __instance.IsDamagedBy(__2) && !__instance.invulnerable)
                Push(__1, __instance.gameObject, 5f);
        }

        [HarmonyPatch(typeof(Berserker), "OnReceiveDamage", new[] { typeof(int), typeof(GameObject), typeof(DamageSource) })]
        [HarmonyPostfix]
        private static void BerserkerReceivedDamage(Berserker __instance)
        {
            if (Stats(__instance.gameObject) is BerserkerStats berserker) berserker.ResistImpulse(complete: false);
        }

        [HarmonyPatch(typeof(Berserker), "OnAnimLeapLand")]
        [HarmonyPostfix]
        private static void LeapLanded(Berserker __instance)
        {
            if (Stats(__instance.gameObject) is not BerserkerStats stats) return;
            stats.MaintainBump();
            PlayCombatFx(__instance.gameObject, PixelFxKind.ShieldBashWave, 2.2f, 0.05f);
        }

        [HarmonyPatch(typeof(Knight), "ShouldSlash")]
        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void KnightSlash(Knight __instance, ref bool __result)
        {
            if (__result || Stats(__instance.gameObject) is not KnightStats
                || __instance._harmless || __instance._cooldown > 0f || __instance._pusher?.enabled == true) return;
            var target = __instance._enemyScanner?.GetClosest();
            var damageable = target != null ? target.GetComponent<Damageable>() : null;
            if (damageable == null || Math.Abs(target.transform.position.x - __instance.transform.position.x) > __instance._slashRange
                || !damageable.IsDamagedBy(DamageSource.Knight)) return;
            __instance._enemy = damageable;
            __result = true;
        }
    }

    [HarmonyPatch]
    internal static class PaymentHooks
    {
        [HarmonyPatch(typeof(Payable), nameof(Payable.TransactionComplete))]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static bool Complete(Payable __instance) => !GiantificationShrine.InterceptComplete(__instance);

        [HarmonyPatch(typeof(Player), nameof(Player.AddCurrencyToSelectedPayable))]
        [HarmonyPrefix]
        private static bool InsertCoin(Player __instance) => GiantificationShrine.BeforeInsertCoin(__instance);

        [HarmonyPatch(typeof(Payable), "SendInteractingPlayer", new[] { typeof(int) })]
        [HarmonyPrefix]
        private static bool SendPlayer(Payable __instance) => !GiantificationShrine.Owns(__instance);

        [HarmonyPatch(typeof(Payable), "SendTransactionStarted", new[] { typeof(Player) })]
        [HarmonyPrefix]
        private static bool SendStarted(Payable __instance) => !GiantificationShrine.Owns(__instance);
    }

#if KTC_GAME_248 || KTC_GAME_250
    private static void ReleaseProjectile(int id)
    {
        if (Projectiles.Remove(id, out var shot))
        {
            shot.Restore();
            NotifyHostDirty();
        }
        GiantificationVisuals.Detach(id);
    }

    [HarmonyPatch]
    internal static class ProjectileHooks
    {
        private readonly record struct ShotSpeed(ArrowAttack Attack, float Normal, float Boosted);

        [HarmonyPatch(typeof(JavelinThrower), "ShouldShootEnemy")]
        [HarmonyPrefix]
        private static void BoostScan(JavelinThrower __instance, out ShotSpeed __state) => BoostShotSpeed(__instance, out __state);

        [HarmonyPatch(typeof(JavelinThrower), "FireArrow", new[] { typeof(int), typeof(bool), typeof(bool) })]
        [HarmonyPrefix]
        private static void BoostFire(JavelinThrower __instance, out ShotSpeed __state) => BoostShotSpeed(__instance, out __state);

        private static void BoostShotSpeed(JavelinThrower __instance, out ShotSpeed __state)
        {
            __state = default;
            if (Stats(__instance.gameObject) is not JavelinStats) return;
            var attack = __instance.ActiveArrowAttack;
            if (attack == null) return;
            __state = new ShotSpeed(attack, attack._shotMagnitude, attack._boostedShotMagnitude);
            attack._shotMagnitude *= GiantificationPolicy.JavelinSpeedScale;
            attack._boostedShotMagnitude *= GiantificationPolicy.JavelinSpeedScale;
        }

        [HarmonyPatch(typeof(JavelinThrower), "ShouldShootEnemy")]
        [HarmonyFinalizer]
        private static Exception RestoreScan(ShotSpeed __state, Exception __exception) => RestoreShotSpeed(__state, __exception);

        [HarmonyPatch(typeof(JavelinThrower), "FireArrow", new[] { typeof(int), typeof(bool), typeof(bool) })]
        [HarmonyFinalizer]
        private static Exception RestoreFire(ShotSpeed __state, Exception __exception) => RestoreShotSpeed(__state, __exception);

        private static Exception RestoreShotSpeed(ShotSpeed __state, Exception __exception)
        {
            if (__state.Attack != null)
            {
                __state.Attack._shotMagnitude = __state.Normal;
                __state.Attack._boostedShotMagnitude = __state.Boosted;
            }
            return __exception;
        }

        [HarmonyPatch(typeof(JavelinThrower), "ShouldShootEnemy")]
        [HarmonyPostfix]
        private static void FindOrdinaryTarget(JavelinThrower __instance, ShotSpeed __state, ref bool __result)
        {
            if (__result || __state.Attack == null || !__instance._hasJavelin || __instance._cooldown > 0f
                || __instance._embarkee?.IsEmbarked == true || __instance._enemyScanner == null) return;
            var root = __instance.gameObject;
            float x = root.transform.position.x;
            var formation = __instance._currentFormation;
            if (formation != null)
            {
#if MONO
                Formation.IFormationUnit member = __instance;
#else
                var member = __instance.Cast<Formation.IFormationUnit>();
#endif
                if (Mathf.Abs(formation.GetXPosForUnit(member) - x) > 1f) return;
            }
#if MONO
            int count = __instance._enemyScanner.GetAll(out GameObject[] candidates);
#else
            int count = __instance._enemyScanner.GetAll(out Il2CppReferenceArray<GameObject> candidates);
#endif
            if (count == 0 || candidates == null) return;
            bool boosted = CampaignSaveData.GetDeityStatus(Statue.Deity.Javelin) == Statue.DeityStatus.Activated;
            int enemyLayer = LayerMask.NameToLayer("Enemies");
            float nearest = float.PositiveInfinity;
            GameObject best = null;
            for (int i = 0; i < count; i++)
            {
                var target = candidates[i];
                if (target == null || !target.activeInHierarchy || target.layer != enemyLayer) continue;
                float distance = Mathf.Abs(target.transform.position.x - x);
                if (distance >= nearest || distance > __instance.shootRange) continue;
                var health = target.GetComponent<Damageable>();
                if (health == null || health.isDead || (health.useHitPoints && health.hitPoints <= 0)
                    || health.surface is not (DamageSurface.Generic or DamageSurface.Armored)
                    || (!health.IsDamagedBy(DamageSource.Arrow) && !health.IsDamagedBy(DamageSource.Knight))
                    || target.GetComponent<Boss>() != null || target.GetComponent<GreedKnight>() != null
                    || target.GetComponent<AnubisWarriorEnemy>() != null || target.GetComponent<Lurker>() != null
                    || target.GetComponent<Squid>() != null || target.GetComponent<Apesh>() != null
                    || target.GetComponent<IJavelinTargetable>()?.ShouldJavelinThrowerAttack() == false
                    || !__state.Attack.CanJavelinHit(root, target, boosted, __instance.skipShootIfDistanceToWall)) continue;
                nearest = distance;
                best = health.gameObject;
            }
            if (best == null) return;
            __instance._shootingTarget = best;
            __result = true;
        }

        [HarmonyPatch(typeof(ArrowAttack), "FireArrowInternal",
            new[] { typeof(GameObject), typeof(Vector3), typeof(bool), typeof(Vector2) })]
        [HarmonyPrefix]
        private static void BeginShot(GameObject __0, out GameObject __state)
        {
            __state = _firingGiant;
            _firingGiant = Stats(__0) is JavelinStats ? __0 : null;
        }

        [HarmonyPatch(typeof(ArrowAttack), "FireArrowInternal",
            new[] { typeof(GameObject), typeof(Vector3), typeof(bool), typeof(Vector2) })]
        [HarmonyFinalizer]
        private static Exception EndShot(GameObject __state, Exception __exception)
        {
            _firingGiant = __state;
            return __exception;
        }

        [HarmonyPatch(typeof(Arrow), "OnEnable")]
        [HarmonyPostfix]
        private static void ArrowEnabled(Arrow __instance)
        {
            var root = __instance.gameObject;
            int id = root.GetInstanceID();
            ReleaseProjectile(id);
            if (IsClient && Mirrors.Count != 0)
                foreach (var mirrored in Mirrors.Values)
                    if (mirrored == root) { RecycledMirrors.Add(id); break; }
            if (_firingGiant == null || __instance._droppableTool == null
                || !GiantificationVisuals.Attach(root, __instance._spriteRenderer)) return;
            Projectiles.Add(id, new Projectile(__instance));
            __instance.hitDamage *= 2;
            NotifyHostDirty();
        }

        [HarmonyPatch(typeof(Arrow), "LateUpdate")]
        [HarmonyPostfix]
        private static void RememberVelocity(Arrow __instance)
        {
            if (Projectiles.Count != 0 && __instance.gameObject.activeInHierarchy
                && Projectiles.TryGetValue(__instance.gameObject.GetInstanceID(), out var shot))
                shot.IncomingVelocity = __instance._rigidbody.linearVelocity;
        }

        // Arrow has no native OnDisable. FastDespawn prefix restores collider ignores before deactivation.
        [HarmonyPatch(typeof(Pool), nameof(Pool.FastDespawn), new[] { typeof(GameObject), typeof(float), typeof(bool) })]
        [HarmonyPrefix, HarmonyPriority(Priority.First)]
        private static void Despawn(GameObject __0, float __1)
        {
            if ((Projectiles.Count != 0 || Mirrors.Count != 0) && __0 != null && __1 <= 0f)
            {
                int id = __0.GetInstanceID();
                ReleaseProjectile(id);
                if (IsClient && Mirrors.Count != 0) RecycledMirrors.Add(id);
            }
        }

        [HarmonyPatch(typeof(Arrow), "HitObject", new[] { typeof(GameObject), typeof(bool) })]
        [HarmonyPrefix, HarmonyPriority(Priority.High)]
        private static bool Hit(Arrow __instance, GameObject __0, bool __1)
        {
            if (Projectiles.Count == 0 || __0 == null || !NetworkBigBoss.HasWorldAuth || __instance._hasHit
                || !Projectiles.TryGetValue(__instance.gameObject.GetInstanceID(), out var shot)) return true;
            var damageable = __0.GetComponentInParent<Damageable>();
            bool ordinaryEnemy = damageable != null && damageable.gameObject.layer == LayerMask.NameToLayer("Enemies")
                && damageable.surface is DamageSurface.Generic or DamageSurface.Armored
                && __0.GetComponentInParent<Wall>() == null && __0.GetComponentInParent<Crusher>() == null
                && __0.GetComponentInParent<GreedGolem>() == null && damageable.IsDamagedBy(__instance._damageSource);
            if (!ordinaryEnemy) return true;
            switch (shot.Tracker.Hit(damageable.GetInstanceID()))
            {
                case GiantJavelinArrowTracker.Impact.Duplicate: return false;
                case GiantJavelinArrowTracker.Impact.Pierce:
                    if (__1)
                    {
                        var collider = __0.GetComponent<Collider2D>();
                        if (collider != null)
                        {
                            Physics2D.IgnoreCollision(__instance._collider, collider, true);
                            shot.PassedColliders.Add(collider);
                        }
                        if (shot.IncomingVelocity.sqrMagnitude > 0f)
                            __instance._rigidbody.linearVelocity = shot.IncomingVelocity;
                    }
                    // Native TryDamage handles hit flash, damage type and the victim's impact audio.
                    __instance.TryDamage(damageable);
                    return false;
                default: return true;
            }
        }
    }
#endif
}
#endif
