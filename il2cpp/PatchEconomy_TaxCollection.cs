using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using static KingdomEnhancedMod.TaxCollectionRules;

namespace KingdomEnhancedMod;

[HarmonyPatch(typeof(Wallet), nameof(Wallet.SetCurrency), new[] { typeof(CurrencyType), typeof(int) })]
internal static class WalletSetCurrencyTaxHook
{
    [HarmonyPostfix]
    private static void Postfix(Wallet __instance, CurrencyType currencyType)
        => PatchEconomy_TaxCollection.OnWalletCurrencyChanged(__instance, currencyType);
}

internal static class PatchEconomy_TaxCollection
{
    private enum Phase { Approach, Collecting, Departing }

    private sealed class ReadyEntry
    {
        internal Character Actor;
        internal Wallet Wallet;
        internal IntPtr WalletPtr;
        internal float FirstReadyAt;
        internal float RetryAt;
    }

    private sealed class TaxSession
    {
        internal readonly int Index;
        internal readonly GameObject Actor;
        internal Character Target;
        internal long TargetId;
        internal IntPtr WalletId;
        internal Phase Phase;
        internal int CollectedFromCurrent, TripCoins, TargetsCollected;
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
    private static readonly Dictionary<IntPtr, ReadyEntry> ReadyCitizens = new();
    private static readonly Dictionary<IntPtr, IntPtr> WalletToChar = new();
    private static readonly List<long> Claims = new(MaxConcurrentCollectors);
    private static readonly List<float> CollectorXs = new(MaxConcurrentCollectors);
    private static readonly HashSet<string> Warnings = new();
#if IL2CPP && !ANDROID
    private static readonly List<Portal> PortalRoster = new();
    private static (IntPtr Set, int Version, int Count) _portalStamp;
#endif

    private static WorldKey _world;
    private static Transform _layer;
    private static GameObject _probe;
    private static float _nextRetryAt, _nextCoinSoundAt;
    private static int _enemyMask;
    private static bool _seeded, _readyActive, _dispatchDirty, _inSelfWalletWrite, _bankFaulted;
    private static bool _loggedFirstDispatch, _loggedFirstCredit;

    internal static void Install()
    {
        BankAssistantCoordinator.TaxCollectionTickHook = Tick;
        BankAssistantCoordinator.TaxCollectionResetHook = Reset;
    }

    internal static void Uninstall()
    {
        BankAssistantCoordinator.TaxCollectionTickHook = null;
        BankAssistantCoordinator.TaxCollectionResetHook = null;
        Reset(false);
    }

    // Restock already ticked before this hook. Tax discovery is driven by wallet writes.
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
#if IL2CPP
            || !Il2CppFastRead.HasWorldAuth() || Il2CppFastRead.IsOnline()
#else
            || !NetworkBigBoss.HasWorldAuth || NetworkBigBoss.IsOnline
#endif
            || !BankAssistantCoordinator.IsCurrentTaxBanker(banker)
            || !TryGetWorld(banker, managers, out WorldKey world, out Transform layer))
        {
            Reset(false);
            return;
        }

        if (world != _world)
        {
            Reset(false);
            _world = world;
        }
        if (ModConfig.AutoTaxCollectionEnabled == null || !ModConfig.AutoTaxCollectionEnabled.Value)
        {
            if (_readyActive || Live(_layer)) Reset(true);
            return;
        }
        _layer = layer;

        if (managers.game.state != Game.State.Playing)
        {
            _readyActive = false;
            return;
        }
        _readyActive = true;
#if IL2CPP
        float delta = Il2CppFastRead.DeltaTime();
        if (Il2CppFastRead.TimeScale() <= 0f || !float.IsFinite(delta) || delta <= 0f) return;
        float now = Il2CppFastRead.TimeNow();
#else
        float delta = Time.deltaTime;
        if (Time.timeScale <= 0f || !float.IsFinite(delta) || delta <= 0f) return;
        float now = Time.time;
#endif
        if (!_seeded) SeedReadyCitizens(managers.kingdom, now);
        TaxCoinFlight.Tick(delta);
        if (Sessions.Count == 0 && (_bankFaulted || ReadyCitizens.Count == 0 || (!_dispatchDirty && now < _nextRetryAt)))
            return;

        if (!TryReadSafety(managers, out Safety safety))
        {
            for (int i = Sessions.Count - 1; i >= 0; i--) EndSession(i, true);
            _dispatchDirty = false;
            _nextRetryAt = now + RetryIntervalSeconds;
            return;
        }

        for (int i = Sessions.Count - 1; i >= 0; i--)
        {
            try
            {
                TaxSession session = Sessions[i];
                if (!BankAssistantCoordinator.TaxReservationValid(session.Index, session.Actor))
                    EndSession(i, false);
                else if (!Advance(session, banker, safety, delta, now))
                    EndSession(i, true);
            }
            catch (Exception e)
            {
                WarnOnce("order", e);
                EndSession(i, true);
            }
        }

        if (!_bankFaulted && Sessions.Count < MaxConcurrentCollectors && ReadyCitizens.Count > 0
            && (_dispatchDirty || now >= _nextRetryAt))
        {
            BuildCandidatesFromReady(safety, now);
            Dispatch(safety);
            _dispatchDirty = false;
            _nextRetryAt = now + RetryIntervalSeconds;
        }
    }

    internal static void OnWalletCurrencyChanged(Wallet wallet, CurrencyType currencyType)
    {
        try
        {
            if (currencyType != CurrencyType.Coins || !_readyActive || _inSelfWalletWrite || wallet == null) return;
            IntPtr walletPtr = wallet.Pointer;
            if (walletPtr == IntPtr.Zero) return;

            int coins = wallet.Coins, cap = wallet.TotalCapacity, threshold = wallet.payTaxesAbove;
            bool paying = wallet._payingTaxes;
            if (!IsWalletTaxableReady(coins, cap, threshold, paying))
            {
                if (WalletToChar.TryGetValue(walletPtr, out IntPtr charPtr)) RemoveReady(charPtr);
                return;
            }

            if (WalletToChar.TryGetValue(walletPtr, out IntPtr existingCharPtr)
                && ReadyCitizens.TryGetValue(existingCharPtr, out ReadyEntry existing))
            {
                existing.RetryAt = 0f;
                if (Sessions.Count < MaxConcurrentCollectors) _dispatchDirty = true;
                return;
            }

            GameObject go = wallet.gameObject;
            if (go == null) return;
            Character c = go.GetComponent<Character>();
            if (!LiveCitizen(c) || !HasTaxableProfession(c)) return;
            Wallet current = c.wallet;
            if (current == null || current.Pointer != walletPtr) return;
            if (AddReady(c, wallet, walletPtr, Time.time) && !IsBoarding(c)) _dispatchDirty = true;
        }
        catch (Exception e) { WarnOnce("wallet event", e); }
    }

    private static bool TryGetWorld(Banker banker, Managers managers, out WorldKey world, out Transform layer)
    {
        world = default;
        var nativeWorld = managers?.world;
        var kingdom = managers?.kingdom;
        var game = managers?.game;
        layer = nativeWorld?.gameLayer;
        if (!Live(layer) || !Live(kingdom) || !Live(game) || !Live(banker)) return false;
#if BIE && IL2CPP && !ANDROID
        var root = FrameWorldContext.LiveLayerRoot(layer);
#else
        var root = layer.gameObject;
#endif
        if (!Live(root)) return false;
#if IL2CPP
        int land = Il2CppFastRead.CurrentLand(game);
        int scene = Il2CppFastRead.SceneHandle(root);
#else
        int land = game.currentLand;
        int scene = root.scene.handle;
#endif
        world = new WorldKey(game.Pointer, nativeWorld.Pointer, layer.Pointer,
            kingdom.Pointer, banker.Pointer, land, scene);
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
        bool outsideDaytime = Live(director) && Live(enemies) && IsDaytimeSafeForOutside(
#if IL2CPP
            Il2CppFastRead.KingdomIsDaytime(kingdom),
#else
            kingdom.isDaytime,
#endif
            director.IsNight, director.currentTime, enemies.isRedMoon, enemies.isDarkness);
        float leftPortal = float.NegativeInfinity, rightPortal = float.PositiveInfinity;
        if (outsideDaytime)
        {
            var portals = kingdom.AllPortals;
            if (portals == null) outsideDaytime = false;
            else
            {
#if IL2CPP && !ANDROID
                foreach (Portal portal in ObservePortals(portals))
#else
                foreach (Portal portal in portals)
#endif
                {
#if IL2CPP
                    if (!Live(portal) || Il2CppFastRead.PortalState(portal) == Portal.State.Destroyed) continue;
#else
                    if (!Live(portal) || portal.state == Portal.State.Destroyed) continue;
#endif
                    float x = Position(portal).x;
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

#if IL2CPP && !ANDROID
    private static List<Portal> ObservePortals(Il2CppSystem.Collections.Generic.HashSet<Portal> source)
    {
        (IntPtr Set, int Version, int Count) stamp = default;
        if (PortalStampCheck.Supported)
        {
            stamp = (source.Pointer, source._version, source._count);
            if (stamp == _portalStamp) return PortalRoster;
        }

        _portalStamp = default;
        PortalRoster.Clear();
        foreach (Portal portal in source) PortalRoster.Add(portal);
        _portalStamp = stamp;
        return PortalRoster;
    }

    private static class PortalStampCheck
    {
        internal static readonly bool Supported = Probe();

        private static bool Probe()
        {
            try
            {
                // Use a scratch set and a null key so the probe needs no game objects.
                var probe = new Il2CppSystem.Collections.Generic.HashSet<Portal>();
                int emptyVersion = probe._version;
                if (probe._count != 0 || !probe.Add(null)) return false;
                int addedVersion = probe._version;
                if (addedVersion == emptyVersion || probe._count != 1 || !probe.Remove(null)) return false;
                int removedVersion = probe._version;
                if (removedVersion == addedVersion || probe._count != 0 || !probe.Add(null)) return false;
                int beforeClear = probe._version;
                if (beforeClear == removedVersion || probe._count != 1) return false;
                probe.Clear();
                return probe._version != beforeClear && probe._count == 0;
            }
            catch { return false; }
        }
    }
#endif

    private static bool Live(UnityEngine.Object value)
    {
#if IL2CPP
        return Il2CppFastRead.IsLive(value);
#else
        return value != null;
#endif
    }

    private static Vector3 Position(Component component)
    {
#if IL2CPP
        return Il2CppFastRead.ComponentPosition(component);
#else
        return component.transform.position;
#endif
    }

    private static Vector3 Position(GameObject obj)
    {
#if IL2CPP
        return Il2CppFastRead.GameObjectPosition(obj);
#else
        return obj.transform.position;
#endif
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
#if IL2CPP
        => Live(c) && Il2CppFastRead.ComponentActiveInHierarchy(c)
            && !Il2CppFastRead.CharacterGrabbed(c) && !Il2CppFastRead.CharacterInert(c)
            && GreekBankScope.IsInCurrentLayer(c)
            && (!Live(c._damageable) || !Il2CppFastRead.DamageableIsDead(c._damageable));
#else
        => c != null && c.gameObject != null && c.gameObject.activeInHierarchy
            && !c.grabbed && !c.inert && GreekBankScope.IsInCurrentLayer(c)
            && (c._damageable == null || !c._damageable.isDead);
#endif

    private static bool HasTaxableProfession(Character c)
    {
        if (HeavyShieldIdentity.IsKnownCareerRoot(c.gameObject)
            || c.GetComponent<Knight>() != null || c.GetComponent<Beggar>() != null
            || c.GetComponent<Worker>() != null
            || c.GetComponent<Berserker>() != null || c.GetComponent<Player>() != null
            || c.GetComponent<Banker>() != null) return false;
        return c.GetComponent<Archer>() != null || c.GetComponent<Farmer>() != null;
    }

    private static bool IsBoarding(Character c)
    {
        Embarkee boat = c.GetComponent<Embarkee>();
        return boat != null && (boat.IsEmbarked || boat.IsTargetingEmbarkable);
    }

    private static bool EligibleRole(Character c)
        => HasTaxableProfession(c) && !IsBoarding(c);

    private static bool AddReady(Character actor, Wallet wallet, IntPtr walletPtr, float now)
    {
        IntPtr id = actor.Pointer;
        if (id == IntPtr.Zero || walletPtr == IntPtr.Zero) return false;
        if (ReadyCitizens.TryGetValue(id, out ReadyEntry previous))
        {
            if (previous.WalletPtr == walletPtr) return false;
            RemoveReady(id);
        }
        if (WalletToChar.TryGetValue(walletPtr, out IntPtr previousOwner)) RemoveReady(previousOwner);
        ReadyCitizens.Add(id, new ReadyEntry { Actor = actor, Wallet = wallet, WalletPtr = walletPtr, FirstReadyAt = now });
        WalletToChar[walletPtr] = id;
        return true;
    }

    private static void RemoveReady(IntPtr id)
    {
        if (ReadyCitizens.Remove(id, out ReadyEntry entry)) WalletToChar.Remove(entry.WalletPtr);
    }

    private static void SeedReadyCitizens(Kingdom kingdom, float now)
    {
        var roster = kingdom._characters;
        if (roster == null) return;
        foreach (Character c in roster)
        {
            try
            {
                if (!LiveCitizen(c)) continue;
                Wallet wallet = c.wallet;
                if (wallet == null || !IsWalletTaxableReady(wallet.Coins, wallet.TotalCapacity,
                        wallet.payTaxesAbove, wallet._payingTaxes) || !HasTaxableProfession(c)) continue;
                AddReady(c, wallet, wallet.Pointer, now);
            }
            catch (Exception e) { WarnOnce("citizen seed", e); }
        }
        _seeded = true;
        _dispatchDirty = ReadyCitizens.Count > 0;
        LogInfo("seeded ready=" + ReadyCitizens.Count);
    }

    private static bool ReadyIdentityValid(IntPtr id, ReadyEntry entry)
        => LiveCitizen(entry.Actor) && entry.Actor.Pointer == id && entry.Wallet != null
            && entry.Actor.wallet?.Pointer == entry.WalletPtr;

    private static void BuildCandidatesFromReady(Safety safety, float now)
    {
        Candidates.Clear();
        // Dictionary.Remove preserves active enumerators on .NET Core 3.0+.
        foreach (var (id, entry) in ReadyCitizens)
        {
            try
            {
                if (!ReadyIdentityValid(id, entry))
                {
                    RemoveReady(id);
                    continue;
                }
                Wallet wallet = entry.Wallet;
                int coins = wallet.Coins, capacity = wallet.TotalCapacity, threshold = wallet.payTaxesAbove;
                bool paying = wallet._payingTaxes;
                if (!IsWalletTaxableReady(coins, capacity, threshold, paying) || !HasTaxableProfession(entry.Actor))
                {
                    RemoveReady(id);
                    continue;
                }
                if (IsBoarding(entry.Actor) || now < entry.RetryAt) continue;
                Vector3 point = Position(entry.Actor);
                if (!SafeAt(point, safety)) continue;
                bool inside = safety.Inside(point.x);
                Candidates.Add(new CitizenCandidate(id.ToInt64(), point.x, coins, capacity,
                    threshold, paying, inside, !inside, entry.FirstReadyAt));
            }
            catch (Exception e)
            {
                RemoveReady(id);
                WarnOnce("ready citizen", e);
            }
        }
    }

    private static void ReadClaims()
    {
        Claims.Clear();
        CollectorXs.Clear();
        foreach (TaxSession session in Sessions)
        {
            if (session.TargetId != 0) Claims.Add(session.TargetId);
            if (session.Actor != null) CollectorXs.Add(Position(session.Actor).x);
        }
    }

    private static bool ReadCandidate(long id, Safety safety, out Character target, out Wallet wallet,
        out Vector3 point)
    {
        target = null;
        wallet = null;
        point = default;
        IntPtr ptr = new IntPtr(id);
        if (!ReadyCitizens.TryGetValue(ptr, out ReadyEntry entry) || !ReadyIdentityValid(ptr, entry)) return false;
        target = entry.Actor;
        wallet = entry.Wallet;
        if (!IsWalletTaxableReady(wallet.Coins, wallet.TotalCapacity, wallet.payTaxesAbove, wallet._payingTaxes)
            || !EligibleRole(target)) return false;
        point = Position(target);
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
                Vector3 position = Position(actor);
                if (MathF.Abs(position.x - point.x) > TeleportThreshold)
                {
                    position.x = safety.EntryX(point.x);
                    if (!SafeAt(position, safety)
                        || !BankAssistantCoordinator.PlaceTaxAssistant(index, actor, position, point.x)) continue;
                }
                else if (!SafeAt(position, safety)) continue;
                session.Bind(target, wallet);
                Sessions.Add(session);
                kept = true;
                CollectorXs.Add(position.x);
                if (!_loggedFirstDispatch)
                {
                    _loggedFirstDispatch = true;
                    LogInfo(FormattableString.Invariant(
                        $"first dispatch slot={index} targetX={point.x:F1} coins={candidate.Coins}/{candidate.Capacity}"));
                }
            }
            finally
            {
                if (!kept) Release(index, actor, true);
            }
        }
    }

    private static bool Advance(TaxSession session, Banker banker, Safety safety, float delta, float now)
    {
        Vector3 position = Position(session.Actor);
        if (session.Phase == Phase.Departing)
        {
            session.MovementElapsed += delta;
            return session.MovementElapsed < MovementTimeoutSeconds
                && BankAssistantCoordinator.MoveTaxAssistant(session.Index, session.Actor, session.DepartureX,
                    DepartureSpeed, delta, out bool arrived) && !arrived;
        }
        if (_bankFaulted)
        {
            Depart(session, safety.Campfire, position.x);
            return true;
        }

        Character target = session.Target;
        if (!LiveCitizen(target) || !SameWallet(session, out Wallet wallet) || !EligibleRole(target))
        {
            FinishTarget(session, safety, position, now);
            return true;
        }
        Vector3 targetPoint = Position(target);
        if (!SafeAt(targetPoint, safety) || !SafeAt(position, safety))
        {
            DeferTargetRetry(session, now);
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
            {
                DeferTargetRetry(session, now);
                Depart(session, safety.Campfire, position.x);
            }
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
            FinishTarget(session, safety, position, now);
            return true;
        }
        if (gap > FollowTriggerDistance)
        {
            session.MovementElapsed += delta;
            if (session.MovementElapsed >= MovementTimeoutSeconds
                || !MoveSafely(session, safety, position, arrivalX, delta, out _))
            {
                DeferTargetRetry(session, now);
                Depart(session, safety.Campfire, position.x);
            }
            return true;
        }
        session.MovementElapsed = 0f;
        if (!BankAssistantCoordinator.FaceTaxAssistant(session.Index, session.Actor, targetX)) return false;

        session.CoinDelay -= delta;
        if (session.CoinDelay > 0f) return true;
        session.CoinDelay = CoinTransferIntervalSeconds;
        int before = wallet.Coins, capacity = wallet.TotalCapacity, threshold = wallet.payTaxesAbove;
        bool paying = wallet._payingTaxes;
        if (!CanContinueCollection(before, capacity, threshold, paying, session.CollectedFromCurrent, session.TripCoins))
        {
            FinishTarget(session, safety, position, now);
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

    private static void WriteWallet(Wallet wallet, int coins)
    {
        try
        {
            _inSelfWalletWrite = true;
            wallet.SetCurrency(CurrencyType.Coins, coins);
        }
        finally { _inSelfWalletWrite = false; }
    }

    private static void DeferTargetRetry(TaxSession session, float now)
    {
        // A freed slot can wake other targets, but a failed settlement cannot wake itself.
        if (ReadyCitizens.TryGetValue(new IntPtr(session.TargetId), out ReadyEntry entry)
            && entry.WalletPtr == session.WalletId)
            entry.RetryAt = now + RetryIntervalSeconds;
    }

    private static void TransferOne(TaxSession session, Banker banker, Wallet wallet, int before, int capacity,
        Vector3 from, float campfireX, float actorX, float now)
    {
        int expected = before - 1;
        // A native setter may throw after mutation; the same-wallet readback is authoritative.
        try { WriteWallet(wallet, expected); }
        catch (Exception) { /* classify from the readback below */ }
        bool walletWriteOk = TryReadWalletAfterWrite(session, out int after);
        if (!walletWriteOk || after != expected)
        {
            if (!walletWriteOk || after != before) WarnOnce("wallet debit indeterminate");
            DeferTargetRetry(session, now);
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
                        try { WriteWallet(current, before); }
                        catch (Exception) { /* verify even if the setter threw */ }
                        refunded = TryReadWalletAfterWrite(session, out int restored) && restored == before;
                    }
                }
                catch (Exception) { /* refund proof is unavailable */ }
                if (!refunded) WarnOnce("wallet refund unconfirmed");
                DeferTargetRetry(session, now);
            }
            else
            {
                _bankFaulted = true;
                RemoveReady(new IntPtr(session.TargetId));
                WarnOnce("bank deposit indeterminate");
            }
            Depart(session, campfireX, actorX);
            return;
        }

        if (session.CollectedFromCurrent == 0) session.TargetsCollected++;
        session.CollectedFromCurrent++;
        session.TripCoins++;
        if (!_loggedFirstCredit)
        {
            _loggedFirstCredit = true;
            LogInfo($"first coin credited slot={session.Index} trip={session.TripCoins}");
        }
        IntPtr id = new IntPtr(session.TargetId);
        if (ReadyCitizens.TryGetValue(id, out ReadyEntry ready) && ready.WalletPtr == session.WalletId
            && after < TriggerCoins(capacity, wallet.payTaxesAbove)) RemoveReady(id);
        TaxCoinFlight.Begin(_layer, from, session.Actor);
        if (now >= _nextCoinSoundAt)
        {
            _nextCoinSoundAt = now + 0.10f;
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

    private static void FinishTarget(TaxSession session, Safety safety, Vector3 position, float now)
    {
        // Keep the just-finished target excluded during this chain decision as well.
        ReadClaims();
        if (!_bankFaulted && session.TripCoins < TripTargetCoins && ReadyCitizens.Count > 0 && SafeAt(position, safety))
        {
            BuildCandidatesFromReady(safety, now);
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
        if (!_bankFaulted && session.TripCoins > 0 && ReadyCitizens.Count > 0) _dispatchDirty = true;
        if (returnHome && session.TripCoins > 0)
            LogInfo($"trip complete slot={session.Index} coins={session.TripCoins} targets={session.TargetsCollected}");
    }

    private static void Release(int index, GameObject actor, bool returnHome)
    {
        try { BankAssistantCoordinator.ReleaseTaxAssistant(index, actor, returnHome); }
        catch (Exception e) { WarnOnce("lease release", e); }
    }

    private static void Reset(bool returnHome)
    {
        _readyActive = false;
        ReadyCitizens.Clear();
        WalletToChar.Clear();
        _seeded = _dispatchDirty = _bankFaulted = false;
        for (int i = Sessions.Count - 1; i >= 0; i--) EndSession(i, returnHome);
        TaxCoinFlight.Clear();
#if IL2CPP && !ANDROID
        _portalStamp = default;
        PortalRoster.Clear();
#endif
        DestroyVisual(_probe);
        _probe = null;
        _layer = null;
        if (!returnHome) // The feature toggle clears work, not this world's first-log markers.
        {
            _world = default;
            _loggedFirstDispatch = _loggedFirstCredit = false;
        }
        _enemyMask = 0;
        _nextRetryAt = _nextCoinSoundAt = 0f;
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

    private static void LogInfo(string message)
    {
        try { KingdomEnhancedPlugin.Instance?.LogSource?.LogInfo("[TaxCollection] " + message); }
        catch (Exception) { /* Diagnostics cannot change a transaction. */ }
    }

    private static class TaxCoinFlight
    {
        private const float Lifetime = 0.42f, ArcHeight = 0.85f, BagHeight = 0.45f;
        private const int CoinPixels = 12;
        private static readonly Slot[] Pool = new Slot[24];
        private static Sprite _sprite;
#if !ANDROID
        private static Material _material;
        private static bool _materialResolved;
#endif
        private static int _activeCount;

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
                    _activeCount++;
                    return;
                }
            }
            catch (Exception e) { WarnOnce("coin visual", e); }
        }

        internal static void Tick(float delta)
        {
            if (_activeCount == 0 || delta <= 0f) return;
            foreach (Slot slot in Pool)
            {
                if (slot == null || !slot.Active) continue;
                try
                {
                    slot.Elapsed += delta;
                    if (slot.Elapsed >= Lifetime || !Live(slot.View))
                    {
                        Recycle(slot);
                        continue;
                    }
                    if (Live(slot.Target))
                    {
                        try
                        {
#if IL2CPP
                            if (Il2CppFastRead.ComponentActiveInHierarchy(slot.Target))
                                slot.End = Il2CppFastRead.Position(slot.Target) + new Vector3(0f, BagHeight, 0f);
#else
                            if (slot.Target.gameObject.activeInHierarchy)
                                slot.End = slot.Target.position + new Vector3(0f, BagHeight, 0f);
#endif
                            else slot.Target = null;
                        }
                        catch (Exception) { slot.Target = null; } // Continue towards the last known endpoint.
                    }
                    float t = slot.Elapsed / Lifetime;
#if IL2CPP
                    // Active flights have 0 < t < 1, matching Lerp's clamped interior.
                    Vector3 from = slot.From, end = slot.End;
                    Vector3 point = new(from.x + (end.x - from.x) * t,
                        from.y + (end.y - from.y) * t, from.z + (end.z - from.z) * t);
                    point.y += ArcHeight * 4f * t * (1f - t);
                    Il2CppFastRead.TransformSetPosition(slot.View.transform, point);
#else
                    Vector3 point = Vector3.Lerp(slot.From, slot.End, t);
                    point.y += ArcHeight * 4f * t * (1f - t);
                    slot.View.transform.position = point;
#endif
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
            if (slot.Active) _activeCount--;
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
                    new Vector2(0.5f, 0.5f), 24f, 0u, SpriteMeshType.FullRect);
            }
            catch (Exception)
            {
                DestroyVisual(texture);
                throw;
            }
        }

        private static Material ResolveMaterial()
        {
#if ANDROID
            return null;
#else
            if (_materialResolved) return _material;
            _materialResolved = true;
            try
            {
                Shader shader = Shader.Find("Sprites/Default");
                if (shader != null) _material = new Material(shader);
            }
            catch (Exception) { _material = null; }
            return _material;
#endif
        }
    }
}
