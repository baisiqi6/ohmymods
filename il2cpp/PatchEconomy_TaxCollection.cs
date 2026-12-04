using System;
using System.Collections.Generic;
using UnityEngine;
using static KingdomEnhancedMod.TaxCollectionRules;

namespace KingdomEnhancedMod;

internal static class PatchEconomy_TaxCollection
{
    private enum Phase { Approach, Collecting, Departing }

    private sealed class TaxSession
    {
        internal readonly int Index;
        internal readonly GameObject Actor;
        internal Character Target;
        internal long TargetId;
        internal IntPtr WalletId;
        internal Phase Phase;
        internal int CollectedFromCurrent, TripCoins;
        internal float MovementElapsed, CoinDelay, DepartureX;

        internal TaxSession(int index, GameObject actor) { Index = index; Actor = actor; }

        internal void Bind(Character target, Wallet wallet)
        {
            Target = target;
            TargetId = target.Pointer.ToInt64();
            WalletId = wallet.Pointer;
            CollectedFromCurrent = 0;
            MovementElapsed = 0f;
            Phase = Phase.Approach;
        }

        internal void Unbind()
        {
            Target = null;
            TargetId = 0;
            WalletId = IntPtr.Zero;
        }
    }

    private readonly record struct WorldKey(IntPtr Game, IntPtr World, IntPtr Layer, IntPtr Kingdom,
        IntPtr Banker, int Land, int Scene);

    private readonly record struct Safety(float Left, float Right, float Campfire, bool OutsideDaytime,
        bool HasLeftPortal, float LeftPortal, bool HasRightPortal, float RightPortal)
    {
        internal bool Inside(float x) => x >= Left && x <= Right;
        internal bool Allows(float x) => float.IsFinite(x) && (Inside(x) || (OutsideDaytime
            && IsPositionSafeOutside(x, Left, Right, HasLeftPortal, LeftPortal, HasRightPortal, RightPortal)));
        internal float EntryX(float targetX) => ComputeEntryX(targetX, Campfire,
            Left, Right, HasLeftPortal, LeftPortal, HasRightPortal, RightPortal);
    }

    private static readonly List<TaxSession> Sessions = new(MaxConcurrentCollectors);
    private static readonly List<CitizenCandidate> Candidates = new();
    private static readonly Dictionary<long, Character> CandidateActors = new();
    private static readonly Dictionary<IntPtr, float> FirstFullAt = new();
    private static readonly HashSet<IntPtr> SeenFull = new();
    private static readonly List<IntPtr> StaleFull = new();
    private static readonly List<long> Claims = new(MaxConcurrentCollectors);
    private static readonly List<float> CollectorXs = new(MaxConcurrentCollectors);
    private static readonly HashSet<string> Warnings = new();

    private static WorldKey _world;
    private static Transform _layer;
    private static GameObject _probe;
    private static float _nextScanAt, _nextCoinSoundAt;
    private static int _enemyMask;

    internal static void Install()
    {
        BankAssistantCoordinator.TaxCollectionTickHook = Tick;
        BankAssistantCoordinator.TaxCollectionResetHook = Reset;
    }

    // Restock already ticked before this hook. Tax discovery uses its own 1s clock.
    private static void Tick(Banker banker, Managers managers, bool _)
    {
        try { TickCore(banker, managers); }
        catch (Exception e)
        {
            WarnOnce("tick", e);
            Reset(false);
        }
    }

    private static void TickCore(Banker banker, Managers managers)
    {
        if (!GreekBankScope.IsActive || ModConfig.Enabled == null || !ModConfig.Enabled.Value
            || !NetworkBigBoss.HasWorldAuth || NetworkBigBoss.IsOnline
            || !BankAssistantCoordinator.IsCurrentTaxBanker(banker)
            || !TryGetWorld(banker, managers, out WorldKey world, out Transform layer))
        {
            Reset(false);
            return;
        }

        if (world != _world) Reset(false);
        if (ModConfig.AutoTaxCollectionEnabled == null || !ModConfig.AutoTaxCollectionEnabled.Value)
        {
            Reset(true);
            return;
        }
        _world = world;
        _layer = layer;

        float delta = Time.deltaTime;
        if (Time.timeScale <= 0f || managers.game.state != Game.State.Playing
            || !float.IsFinite(delta) || delta <= 0f) return;

        TaxCoinFlight.Tick(delta);
        float now = Time.time;
        bool scanDue = now >= _nextScanAt;
        if (!scanDue && Sessions.Count == 0) return;
        if (!TryReadSafety(managers, out Safety safety))
        {
            for (int i = Sessions.Count - 1; i >= 0; i--) EndSession(i, true);
            _nextScanAt = now + ScanIntervalSeconds;
            return;
        }

        bool scanned = false;
        if (scanDue)
        {
            Scan(managers.kingdom, safety, now);
            _nextScanAt = now + ScanIntervalSeconds;
            scanned = true;
        }

        for (int i = Sessions.Count - 1; i >= 0; i--)
        {
            try
            {
                TaxSession session = Sessions[i];
                if (!BankAssistantCoordinator.TaxReservationValid(session.Index, session.Actor))
                    EndSession(i, false);
                else if (!Advance(session, banker, managers.kingdom, safety, delta, now, ref scanned))
                    EndSession(i, true);
            }
            catch (Exception e)
            {
                WarnOnce("order", e);
                EndSession(i, true);
            }
        }

        if (scanDue) Dispatch(safety);
    }

    private static bool TryGetWorld(Banker banker, Managers managers, out WorldKey world, out Transform layer)
    {
        world = default;
        layer = managers?.world?.gameLayer;
        if (layer == null || layer.gameObject == null || managers.kingdom == null
            || managers.game == null || banker == null) return false;
        world = new WorldKey(managers.game.Pointer, managers.world.Pointer, layer.Pointer,
            managers.kingdom.Pointer, banker.Pointer, managers.game.currentLand, layer.gameObject.scene.handle);
        return world.Game != IntPtr.Zero && world.World != IntPtr.Zero && world.Layer != IntPtr.Zero
            && world.Kingdom != IntPtr.Zero && world.Banker != IntPtr.Zero;
    }

    private static bool TryReadSafety(Managers managers, out Safety safety)
    {
        safety = default;
        Kingdom kingdom = managers.kingdom;
        if (!BankAssistantCoordinator.TryGetWallInterior(kingdom, out float left, out float right)) return false;
        float campfire = kingdom.campfirePosition;
        if (!float.IsFinite(campfire)) return false;

        var director = managers.director;
        var enemies = managers.enemies;
        bool outsideDaytime = director != null && enemies != null && IsDaytimeSafeForOutside(
            kingdom.isDaytime, director.IsNight, director.currentTime, enemies.isRedMoon, enemies.isDarkness);
        float leftPortal = float.NegativeInfinity, rightPortal = float.PositiveInfinity;
        if (outsideDaytime)
        {
            var portals = kingdom.AllPortals;
            if (portals == null) outsideDaytime = false;
            else
            {
                foreach (Portal portal in portals)
                {
                    if (portal == null || portal.state == Portal.State.Destroyed) continue;
                    float x = portal.transform.position.x;
                    if (!float.IsFinite(x)) { outsideDaytime = false; break; }
                    if (x < left && x > leftPortal) leftPortal = x;
                    if (x > right && x < rightPortal) rightPortal = x;
                }
            }
        }
        safety = new Safety(left, right, campfire, outsideDaytime,
            float.IsFinite(leftPortal), leftPortal, float.IsFinite(rightPortal), rightPortal);
        return true;
    }

    private static bool SafeAt(Vector3 point, Safety safety)
    {
        if (!safety.Allows(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z)) return false;
        try
        {
            if (_enemyMask == 0) _enemyMask = LayerMask.GetMask("Enemies");
            if (_enemyMask == 0) return false;
            if (_probe == null)
            {
                _probe = new GameObject("KEM_TaxCollectionProbe");
                _probe.transform.SetParent(_layer, false);
            }
            Transform probe = _probe.transform;
            probe.position = point;
            float radius = safety.Inside(point.x) ? WallEnemyRadius : OutsideEnemyRadius;
            // Vertical envelope covers overhead flyers (e.g. floaters/squids) above the citizen.
            return Scanner.ScanClosest(probe, radius, _enemyMask, null, radius, 10f, true) == null;
        }
        catch (Exception e)
        {
            WarnOnce("enemy scan", e);
            return false;
        }
    }

    private static bool LiveCitizen(Character c)
        => c != null && c.gameObject != null && c.gameObject.activeInHierarchy
            && !c.grabbed && !c.inert && GreekBankScope.IsInCurrentLayer(c)
            && (c._damageable == null || !c._damageable.isDead);

    private static bool EligibleRole(Character c)
    {
        if (c.GetComponent<Knight>() != null || c.GetComponent<Beggar>() != null
            || c.GetComponent<Peasant>() != null || c.GetComponent<Worker>() != null
            || c.GetComponent<Berserker>() != null || c.GetComponent<Player>() != null
            || c.GetComponent<Banker>() != null) return false;
        if (c.GetComponent<Archer>() == null && c.GetComponent<Farmer>() == null
            && c.GetComponent<Fisher>() == null) return false;
        Embarkee boat = c.GetComponent<Embarkee>();
        return boat == null || (!boat.IsEmbarked && !boat.IsTargetingEmbarkable);
    }

    private static void Scan(Kingdom kingdom, Safety safety, float now)
    {
        Candidates.Clear();
        CandidateActors.Clear();
        SeenFull.Clear();
        var roster = kingdom._characters;
        if (roster != null)
        {
            foreach (Character c in roster)
            {
                try
                {
                    if (!LiveCitizen(c)) continue;
                    Wallet wallet = c.wallet;
                    if (wallet == null) continue;
                    int coins = wallet.Coins, capacity = wallet.TotalCapacity, threshold = wallet.payTaxesAbove;
                    bool paying = wallet._payingTaxes;
                    // Do not perform role/boat component lookups on the common non-full wallet.
                    if (!IsWalletTaxableFull(coins, capacity, threshold, paying) || !EligibleRole(c)) continue;
                    IntPtr id = c.Pointer;
                    if (id == IntPtr.Zero || !SeenFull.Add(id)) continue;
                    if (!FirstFullAt.TryGetValue(id, out float firstFull))
                        FirstFullAt.Add(id, firstFull = now);
                    // Native SetCurrency clamps to capacity. An over-capacity wallet cannot
                    // guarantee both a one-coin debit and restoration of the original amount.
                    if (coins > capacity) continue;
                    Vector3 point = c.transform.position;
                    if (!SafeAt(point, safety)) continue;
                    bool inside = safety.Inside(point.x);
                    Candidates.Add(new CitizenCandidate(id.ToInt64(), point.x, coins, capacity,
                        threshold, paying, inside, !inside, firstFull));
                    CandidateActors.Add(id.ToInt64(), c);
                }
                catch (Exception e) { WarnOnce("citizen scan", e); }
            }
        }
        StaleFull.Clear();
        foreach (IntPtr id in FirstFullAt.Keys)
            if (!SeenFull.Contains(id)) StaleFull.Add(id);
        foreach (IntPtr id in StaleFull) FirstFullAt.Remove(id);
        StaleFull.Clear();
    }

    private static void ReadClaims()
    {
        Claims.Clear();
        CollectorXs.Clear();
        foreach (TaxSession session in Sessions)
        {
            if (session.TargetId != 0) Claims.Add(session.TargetId);
            if (session.Actor != null) CollectorXs.Add(session.Actor.transform.position.x);
        }
    }

    private static bool ReadCandidate(long id, Safety safety, out Character target, out Wallet wallet,
        out Vector3 point)
    {
        wallet = null;
        point = default;
        if (!CandidateActors.TryGetValue(id, out target) || !LiveCitizen(target)
            || target.Pointer.ToInt64() != id) return false;
        wallet = target.wallet;
        if (wallet == null || wallet.Pointer == IntPtr.Zero) return false;
        int coins = wallet.Coins, capacity = wallet.TotalCapacity;
        if (coins > capacity || !IsWalletTaxableFull(coins, capacity, wallet.payTaxesAbove, wallet._payingTaxes)
            || !EligibleRole(target)) return false;
        point = target.transform.position;
        return SafeAt(point, safety);
    }

    private static void Dispatch(Safety safety)
    {
        ReadClaims();
        while (Sessions.Count < MaxConcurrentCollectors
            && TrySelectNewTarget(Candidates, Claims, CollectorXs, out CitizenCandidate candidate))
        {
            Claims.Add(candidate.TargetId); // Also exclude failed attempts from this dispatch pass.
            if (!ReadCandidate(candidate.TargetId, safety, out Character target, out Wallet wallet, out Vector3 point))
                continue;
            if (!BankAssistantCoordinator.TryReserveForTax(MaxConcurrentCollectors, out int index, out GameObject actor))
                break;

            bool kept = false;
            try
            {
                var session = new TaxSession(index, actor);
                Vector3 position = actor.transform.position;
                if (MathF.Abs(position.x - point.x) > TeleportThreshold)
                {
                    position.x = safety.EntryX(point.x);
                    if (!SafeAt(position, safety)
                        || !BankAssistantCoordinator.PlaceTaxAssistant(index, actor, position, point.x)) continue;
                }
                session.Bind(target, wallet);
                Sessions.Add(session);
                kept = true;
                CollectorXs.Add(position.x);
            }
            finally
            {
                if (!kept) Release(index, actor, true);
            }
        }
    }

    private static bool Advance(TaxSession session, Banker banker, Kingdom kingdom, Safety safety,
        float delta, float now, ref bool scanned)
    {
        Vector3 position = session.Actor.transform.position;
        if (session.Phase == Phase.Departing)
        {
            session.MovementElapsed += delta;
            return session.MovementElapsed < MovementTimeoutSeconds
                && BankAssistantCoordinator.MoveTaxAssistant(session.Index, session.Actor, session.DepartureX,
                    DepartureSpeed, delta, out bool arrived) && !arrived;
        }

        Character target = session.Target;
        if (!LiveCitizen(target) || !SameWallet(session, out Wallet wallet) || !EligibleRole(target))
        {
            FinishTarget(session, kingdom, safety, position, now, ref scanned);
            return true;
        }
        Vector3 targetPoint = target.transform.position;
        if (!SafeAt(targetPoint, safety) || !SafeAt(position, safety))
        {
            Depart(session, safety.Campfire, position.x);
            return true;
        }

        float targetX = targetPoint.x;
        float gap = MathF.Abs(targetX - position.x);
        float arrivalX = targetX + (position.x <= targetX ? -StandoffDistance : StandoffDistance);
        if (session.Phase == Phase.Approach)
        {
            session.MovementElapsed += delta;
            if (session.MovementElapsed >= MovementTimeoutSeconds
                || !MoveSafely(session, safety, position, arrivalX, delta, out bool arrived))
                Depart(session, safety.Campfire, position.x);
            else if (arrived)
            {
                session.Phase = Phase.Collecting;
                session.MovementElapsed = 0f;
                session.CoinDelay = CoinTransferIntervalSeconds;
            }
            return true;
        }

        if (gap > MaxFollowDistance)
        {
            FinishTarget(session, kingdom, safety, position, now, ref scanned);
            return true;
        }
        if (gap > FollowTriggerDistance)
        {
            session.MovementElapsed += delta;
            if (session.MovementElapsed >= MovementTimeoutSeconds
                || !MoveSafely(session, safety, position, arrivalX, delta, out _))
                Depart(session, safety.Campfire, position.x);
            return true;
        }
        session.MovementElapsed = 0f;
        if (!BankAssistantCoordinator.FaceTaxAssistant(session.Index, session.Actor, targetX)) return false;

        session.CoinDelay -= delta;
        if (session.CoinDelay > 0f) return true;
        session.CoinDelay = CoinTransferIntervalSeconds;
        int before = wallet.Coins, capacity = wallet.TotalCapacity, threshold = wallet.payTaxesAbove;
        bool paying = wallet._payingTaxes;
        if (before > capacity
            || !CanContinueCollection(before, capacity, threshold, paying, session.CollectedFromCurrent, session.TripCoins))
        {
            FinishTarget(session, kingdom, safety, position, now, ref scanned);
            return true;
        }

        TransferOne(session, banker, wallet, before, capacity, targetPoint, safety.Campfire, position.x, now);
        return true;
    }

    private static bool MoveSafely(TaxSession session, Safety safety, Vector3 position, float x,
        float delta, out bool arrived)
    {
        arrived = false;
        Vector3 next = position;
        float step = ApproachSpeed * delta;
        next.x += Math.Clamp(x - position.x, -step, step);
        return (position.x == next.x || SafeAt(next, safety))
            && BankAssistantCoordinator.MoveTaxAssistant(session.Index, session.Actor, x, ApproachSpeed, delta, out arrived);
    }

    private static bool SameWallet(TaxSession session, out Wallet wallet)
    {
        wallet = null;
        Character target = session.Target;
        if (target == null || target.Pointer.ToInt64() != session.TargetId) return false;
        wallet = target.wallet;
        return wallet != null && wallet.Pointer == session.WalletId;
    }

    private static bool TryReadWalletAfterWrite(TaxSession session, out int coins)
    {
        coins = 0;
        try
        {
            if (!SameWallet(session, out Wallet current)) return false;
            coins = current.Coins;
            return true;
        }
        catch (Exception) { return false; }
    }

    private static void TransferOne(TaxSession session, Banker banker, Wallet wallet, int before, int capacity,
        Vector3 from, float campfireX, float actorX, float now)
    {
        int expected = before - 1;
        // A native setter may throw after mutation; the same-wallet readback is authoritative.
        try { wallet.SetCurrency(CurrencyType.Coins, expected); }
        catch (Exception) { /* classify from the readback below */ }
        bool walletWriteOk = TryReadWalletAfterWrite(session, out int after);
        if (!walletWriteOk || after != expected)
        {
            if (!walletWriteOk || after != before) WarnOnce("wallet debit indeterminate");
            Depart(session, campfireX, actorX);
            return;
        }

        TaxBankDepositOutcome outcome;
        try { outcome = PatchEconomy_Banker.TryDepositOneForTax(banker); }
        catch (Exception e)
        {
            WarnOnce("bank deposit indeterminate", e);
            outcome = TaxBankDepositOutcome.Indeterminate;
        }
        if (outcome != TaxBankDepositOutcome.Applied)
        {
            if (outcome == TaxBankDepositOutcome.NotApplied)
            {
                bool refunded = false;
                try
                {
                    if (SameWallet(session, out Wallet current) && current.Coins == expected
                        && current.TotalCapacity >= before)
                    {
                        try { current.SetCurrency(CurrencyType.Coins, before); }
                        catch (Exception) { /* verify even if the setter threw */ }
                        refunded = TryReadWalletAfterWrite(session, out int restored) && restored == before;
                    }
                }
                catch (Exception) { /* refund proof is unavailable */ }
                if (!refunded) WarnOnce("wallet refund unconfirmed");
            }
            else WarnOnce("bank deposit indeterminate");
            Depart(session, campfireX, actorX);
            return;
        }

        if (after < capacity) FirstFullAt.Remove(new IntPtr(session.TargetId));
        session.CollectedFromCurrent++;
        session.TripCoins++;
        TaxCoinFlight.Begin(_layer, from, session.Actor);
        if (now >= _nextCoinSoundAt)
        {
            _nextCoinSoundAt = now + 0.12f;
            try
            {
                var sound = wallet.payTaxesSound;
                if (sound == null) sound = wallet.currencyPickupSound?[CurrencyType.Coins];
                if (sound != null) sound.Play(from, false, false, false);
            }
            catch (Exception e) { WarnOnce("coin sound", e); }
        }

        if (session.TripCoins >= TripTargetCoins) Depart(session, campfireX, actorX);
    }

    private static void FinishTarget(TaxSession session, Kingdom kingdom, Safety safety, Vector3 position,
        float now, ref bool scanned)
    {
        // Keep the just-finished target excluded during this chain decision as well.
        ReadClaims();
        if (session.TripCoins < TripTargetCoins && SafeAt(position, safety))
        {
            if (!scanned)
            {
                Scan(kingdom, safety, now);
                scanned = true;
            }
            while (TrySelectChainTarget(Candidates, Claims, position.x, session.TripCoins, out var next))
            {
                if (ReadCandidate(next.TargetId, safety, out Character target, out Wallet wallet,
                        out Vector3 point) && MathF.Abs(point.x - position.x) <= ChainRadius)
                {
                    session.Bind(target, wallet);
                    return;
                }
                Claims.Add(next.TargetId);
            }
        }
        Depart(session, safety.Campfire, position.x);
    }

    private static void Depart(TaxSession session, float campfireX, float actorX)
    {
        session.Unbind();
        session.Phase = Phase.Departing;
        session.MovementElapsed = 0f;
        session.DepartureX = actorX + Math.Clamp(campfireX - actorX, -DepartureDistance, DepartureDistance);
    }

    private static void EndSession(int i, bool returnHome)
    {
        TaxSession session = Sessions[i];
        Sessions.RemoveAt(i);
        Release(session.Index, session.Actor, returnHome);
    }

    private static void Release(int index, GameObject actor, bool returnHome)
    {
        try { BankAssistantCoordinator.ReleaseTaxAssistant(index, actor, returnHome); }
        catch (Exception e) { WarnOnce("lease release", e); }
    }

    private static void Reset(bool returnHome)
    {
        for (int i = Sessions.Count - 1; i >= 0; i--) EndSession(i, returnHome);
        TaxCoinFlight.Clear();
        DestroyVisual(_probe);
        _probe = null;
        _layer = null;
        _world = default;
        _enemyMask = 0;
        _nextScanAt = _nextCoinSoundAt = 0f;
        FirstFullAt.Clear();
        SeenFull.Clear();
        StaleFull.Clear();
        CandidateActors.Clear();
        Candidates.Clear();
        Claims.Clear();
        CollectorXs.Clear();
    }

    private static void DestroyVisual(UnityEngine.Object obj)
    {
        try { if (obj != null) UnityEngine.Object.Destroy(obj); }
        catch (Exception e) { WarnOnce("visual destruction", e); }
    }

    private static void WarnOnce(string reason, Exception e = null)
    {
        if (!Warnings.Add(reason)) return;
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogWarning("[TaxCollection] " + reason
            + (e == null ? "" : ": " + e.GetType().Name)); }
        catch (Exception) { /* Diagnostics cannot change a transaction. */ }
    }

    private static class TaxCoinFlight
    {
        private const float Lifetime = 0.26f, ArcHeight = 0.55f, BagHeight = 0.45f;
        private const int CoinPixels = 12;
        private static readonly Slot[] Pool = new Slot[24];
        private static Sprite _sprite;
        private static Material _material;
        private static bool _materialResolved;

        private sealed class Slot
        {
            internal GameObject View;
            internal SpriteRenderer Renderer;
            internal Transform Target;
            internal Vector3 From, End;
            internal float Elapsed;
            internal bool Active;
        }

        internal static void Begin(Transform layer, Vector3 from, GameObject collector)
        {
            try
            {
                SpriteRenderer source = collector.GetComponentInChildren<SpriteRenderer>();
                if (source == null) return;
                if (_sprite == null) _sprite = CreateSprite();
                if (_sprite == null) return;
                for (int i = 0; i < Pool.Length; i++)
                {
                    Slot slot = Pool[i] ??= new Slot();
                    if (slot.Active) continue;
                    if (slot.View == null)
                    {
                        slot.View = new GameObject("KEM_TaxCoinFlight");
                        slot.View.SetActive(false);
                        slot.View.transform.SetParent(layer, false);
                    }
                    if (slot.Renderer == null)
                    {
                        slot.Renderer = slot.View.AddComponent<SpriteRenderer>();
                        Material material = ResolveMaterial();
                        if (material != null) slot.Renderer.sharedMaterial = material;
                    }
                    slot.Renderer.sprite = _sprite;
                    slot.Renderer.sortingLayerID = source.sortingLayerID;
                    slot.Renderer.sortingOrder = source.sortingOrder + 2;
                    slot.Target = collector.transform;
                    slot.From = from + new Vector3(0f, BagHeight, 0f);
                    slot.End = slot.Target.position + new Vector3(0f, BagHeight, 0f);
                    slot.Elapsed = 0f;
                    slot.View.transform.position = slot.From;
                    slot.View.SetActive(true);
                    slot.Active = true;
                    return;
                }
            }
            catch (Exception e) { WarnOnce("coin visual", e); }
        }

        internal static void Tick(float delta)
        {
            if (delta <= 0f) return;
            foreach (Slot slot in Pool)
            {
                if (slot == null || !slot.Active) continue;
                try
                {
                    slot.Elapsed += delta;
                    if (slot.Elapsed >= Lifetime || slot.View == null)
                    {
                        Recycle(slot);
                        continue;
                    }
                    if (slot.Target != null)
                    {
                        try
                        {
                            if (slot.Target.gameObject.activeInHierarchy)
                                slot.End = slot.Target.position + new Vector3(0f, BagHeight, 0f);
                            else slot.Target = null;
                        }
                        catch (Exception) { slot.Target = null; } // Continue towards the last known endpoint.
                    }
                    float t = slot.Elapsed / Lifetime;
                    Vector3 point = Vector3.Lerp(slot.From, slot.End, t);
                    point.y += ArcHeight * 4f * t * (1f - t);
                    slot.View.transform.position = point;
                }
                catch (Exception e)
                {
                    WarnOnce("coin flight update", e);
                    Recycle(slot);
                }
            }
        }

        private static void Recycle(Slot slot)
        {
            slot.Active = false;
            slot.Target = null;
            try { if (slot.View != null) slot.View.SetActive(false); }
            catch (Exception) { DestroyVisual(slot.View); slot.View = null; slot.Renderer = null; }
        }

        internal static void Clear()
        {
            for (int i = 0; i < Pool.Length; i++)
            {
                if (Pool[i] == null) continue;
                Recycle(Pool[i]);
                DestroyVisual(Pool[i].View);
                Pool[i] = null;
            }
        }

        private static Sprite CreateSprite()
        {
            var texture = new Texture2D(CoinPixels, CoinPixels, TextureFormat.RGBA32, false);
            try
            {
                var pixels = new Color32[CoinPixels * CoinPixels];
                float center = (CoinPixels - 1) * 0.5f;
                for (int y = 0; y < CoinPixels; y++)
                for (int x = 0; x < CoinPixels; x++)
                {
                    float dx = x - center, dy = y - center;
                    float radius = MathF.Sqrt(dx * dx + dy * dy);
                    if (radius > 5.6f) continue;
                    pixels[y * CoinPixels + x] = dx < -1.6f && dy > 1.4f && radius < 3.4f
                        ? new Color32(255, 244, 190, 255)
                        : radius > 4.6f ? new Color32(176, 122, 22, 255) : new Color32(247, 199, 66, 255);
                }
                texture.SetPixels32(pixels);
                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.Apply(false, false);
                return Sprite.Create(texture, new Rect(0f, 0f, CoinPixels, CoinPixels),
                    new Vector2(0.5f, 0.5f), 32f, 0u, SpriteMeshType.FullRect);
            }
            catch (Exception)
            {
                DestroyVisual(texture);
                throw;
            }
        }

        private static Material ResolveMaterial()
        {
            if (_materialResolved) return _material;
            _materialResolved = true;
            try
            {
                Shader shader = Shader.Find("Sprites/Default");
                if (shader != null) _material = new Material(shader);
            }
            catch (Exception) { _material = null; }
            return _material;
        }
    }
}
