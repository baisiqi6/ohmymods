using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>Main-thread snapshots fed by existing lifecycle hooks and native kingdom rosters.</summary>
internal static class WorldEntityRegistry
{
#if !ANDROID
    private const int MaxArrows = 2048;
#endif
    private static readonly Dictionary<IntPtr, Banker> Bankers = new();
    private static readonly Dictionary<IntPtr, Knight> Knights = new();
    private static readonly Dictionary<IntPtr, Knight> InactiveKnights = new();
    private static readonly Dictionary<IntPtr, Wall> Walls = new();
    private static readonly Dictionary<IntPtr, WorldEatingSerpent> Serpents = new();
    private static readonly Dictionary<IntPtr, PoolEntry<Archer>> Archers = new();
    private static readonly Dictionary<IntPtr, IntPtr> ArchersByRoot = new();
#if MONO
    private static readonly HashSet<Archer> TrackedArchers = new(MonoRefEqualityComparer<Archer>.Instance);
#endif
#if !ANDROID
    private static readonly Dictionary<IntPtr, PoolEntry<Arrow>> Arrows = new();
    private static readonly Dictionary<IntPtr, IntPtr> ArrowsByRoot = new();
#endif
    private static IntPtr _seededBankersWorld, _seededKnightsWorld, _seededWallsWorld, _seededArchersWorld;

    private readonly struct PoolEntry<T>
    {
        internal readonly T Entity;
        internal readonly IntPtr RootPtr;
        internal readonly int GoId;

        internal PoolEntry(T entity, GameObject root)
        {
            Entity = entity;
            RootPtr = root.Pointer;
            GoId = root.GetInstanceID();
        }
    }

    internal static readonly Action<Archer> ObserveArcherDelegate = ObserveArcher;

    internal static bool NeedsArcherObservation(IntPtr pointer)
        => pointer != IntPtr.Zero && !Archers.ContainsKey(pointer);

#if MONO
    internal static bool NeedsArcherObservation(Archer archer) => archer is not null && !TrackedArchers.Contains(archer);
#endif

    internal static void Install()
    {
        UnitScanCache.CrossbowmanMarkersProvider = CrossbowmanLifecycle.CopyActiveMarkers;
        UnitScanCache.SerpentsProvider = SnapshotActiveSerpents;
        UnitScanCache.KnightsProvider = SnapshotActiveKnights;
        UnitScanCache.ArchersProvider = SnapshotActiveArchers;
        PatchEconomy_Banker.ActiveBankersProvider = SnapshotActiveBankers;
        HeroArcherWallPierce.ActiveWallsProvider = SnapshotActiveWalls;
#if !ANDROID
        PatchPerformance_NightVolley.ActiveArrowCountProvider = CountActiveArrows;
#endif

        PatchWorld_SerpentLeash.OnSerpentEnabled = ObserveSerpent;
        PatchEconomy_Banker.OnBankerObserved = ObserveBanker;
        PatchEconomy_Banker.OnBankerDestroyed = RemoveBanker;
        Knight_OnEnable_KnightStyleRederive_Patch.OnKnightEnabled = ObserveKnight;
        PatchRoles_SamuraiPowerDash.OnKnightObserved = ObserveKnight;
        PatchArcher_Options.OnArcherObserved = ObserveArcherDelegate;
#if !ANDROID
        PatchArcher_Options.OnArrowEnabled = ObserveArrow;
#endif
        HeroRecruitment.DespawnPatch.OnImmediatePoolDespawn = OnImmediatePoolDespawn;
        WallEngineersPatches.OnWallDisabled = RemoveWall;
        WallEngineersPatches.OnKingdomDisabled = ResetForWorldChange;
    }

    internal static void ResetForWorldChange()
    {
#if !ANDROID
        OptionalQoLScope.InvalidateFrameCache();
#endif
        Bankers.Clear();
        Knights.Clear();
        InactiveKnights.Clear();
        Walls.Clear();
        Serpents.Clear();
        ClearArchers();
#if !ANDROID
        Arrows.Clear();
        ArrowsByRoot.Clear();
#endif
        _seededBankersWorld = IntPtr.Zero;
        _seededKnightsWorld = IntPtr.Zero;
        _seededWallsWorld = IntPtr.Zero;
        _seededArchersWorld = IntPtr.Zero;
    }

    private static void ClearArchers()
    {
        Archers.Clear();
        ArchersByRoot.Clear();
#if MONO
        TrackedArchers.Clear();
#endif
    }

    private static void ObserveSerpent(WorldEatingSerpent serpent) => Observe(Serpents, serpent);
    private static void ObserveBanker(Banker banker) => Observe(Bankers, banker);
    private static void ObserveKnight(Knight knight)
    {
        try
        {
            if (knight is null) return;
            IntPtr pointer = knight.Pointer;
            if (pointer == IntPtr.Zero) return;
            Knights.TryAdd(pointer, knight);
            InactiveKnights.Remove(pointer);
        }
        catch { }
    }
    private static void RemoveBanker(Banker banker) => Forget(Bankers, banker);
    private static void RemoveWall(Wall wall) => Forget(Walls, wall);

    private static void Observe<T>(Dictionary<IntPtr, T> entries, T entity) where T : Component
    {
        try { Track(entries, entity); }
        catch { } // An unavailable wrapper cannot block the existing patch.
    }

    private static void Track<T>(Dictionary<IntPtr, T> entries, T entity) where T : Component
    {
        // Managed null check and Pointer only on the per-Update path.
        if (entity is null) return;
        IntPtr pointer = entity.Pointer;
        if (pointer != IntPtr.Zero) entries.TryAdd(pointer, entity);
    }

    private static void Forget<T>(Dictionary<IntPtr, T> entries, T entity) where T : Component
    {
        try { if (entity is not null) entries.Remove(entity.Pointer); }
        catch { }
    }

    private static void ObserveArcher(Archer archer)
    {
        try { TrackPooled(Archers, ArchersByRoot, archer); }
        catch { }
    }

#if !ANDROID
    private static void ObserveArrow(Arrow arrow)
    {
        try { TrackPooled(Arrows, ArrowsByRoot, arrow, MaxArrows); }
        catch { }
    }
#endif

    private static void TrackPooled<T>(Dictionary<IntPtr, PoolEntry<T>> entries,
        Dictionary<IntPtr, IntPtr> byRoot, T entity, int cap = int.MaxValue) where T : Component
    {
        if (entity is null) return;
        IntPtr pointer = entity.Pointer;
        if (pointer == IntPtr.Zero || entries.ContainsKey(pointer) || entries.Count >= cap) return;
        var root = entity.gameObject;
        if (root == null || !root.activeInHierarchy) return;
        var entry = new PoolEntry<T>(entity, root);
        if (byRoot.TryGetValue(entry.RootPtr, out IntPtr previous)) RemovePooledEntry(entries, previous);
        entries.Add(pointer, entry);
        byRoot[entry.RootPtr] = pointer;
#if MONO
        if (entity is Archer archer) TrackedArchers.Add(archer);
#endif
    }

    private static void RemovePooledEntry<T>(Dictionary<IntPtr, PoolEntry<T>> entries, IntPtr pointer)
    {
#if MONO
        if (entries.Remove(pointer, out var entry) && entry.Entity is Archer archer) TrackedArchers.Remove(archer);
#else
        entries.Remove(pointer);
#endif
    }

    private static void OnImmediatePoolDespawn(GameObject root)
    {
        if (root == null || root.activeInHierarchy) return;
        IntPtr rootPtr = root.Pointer;
#if ANDROID
        if (!ArchersByRoot.ContainsKey(rootPtr)) return;
#else
        if (!ArrowsByRoot.ContainsKey(rootPtr) && !ArchersByRoot.ContainsKey(rootPtr)) return;
#endif
        int goId = root.GetInstanceID();
#if !ANDROID
        RemovePooledRoot(Arrows, ArrowsByRoot, rootPtr, goId);
#endif
        RemovePooledRoot(Archers, ArchersByRoot, rootPtr, goId);
    }

    private static void RemovePooledRoot<T>(Dictionary<IntPtr, PoolEntry<T>> entries,
        Dictionary<IntPtr, IntPtr> byRoot, IntPtr rootPtr, int goId)
    {
        if (byRoot.TryGetValue(rootPtr, out IntPtr pointer)
            && entries.TryGetValue(pointer, out var entry) && entry.GoId == goId)
        {
            RemovePooledEntry(entries, pointer);
            byRoot.Remove(rootPtr);
        }
    }

#if !ANDROID
    private static int CountActiveArrows()
    {
        List<(IntPtr Entity, IntPtr Root)> stale = null;
        foreach (var pair in Arrows)
        {
            try { if (IsActive(pair.Value.Entity)) continue; }
            catch { } // A dead wrapper can throw when its native root is read.
            (stale ??= new()).Add((pair.Key, pair.Value.RootPtr));
        }
        if (stale != null)
        {
            foreach (var (entity, root) in stale)
            {
                Arrows.Remove(entity);
                ArrowsByRoot.Remove(root);
            }
        }
        return Arrows.Count;
    }
#endif

    private static T[] FindActive<T>() where T : Component
        => UnityEngine.Object.FindObjectsOfType<T>();

    private static bool TryReadActivity(Component entity, out bool active)
    {
        active = false;
        try
        {
            if (entity == null || entity.Pointer == IntPtr.Zero) return false;
            var root = entity.gameObject;
            if (root == null) return false;
            active = root.activeInHierarchy;
            return true;
        }
        catch (ObjectCollectedException) { return false; }
    }

    private static bool IsActive(Component entity) => TryReadActivity(entity, out bool active) && active;

    private static T[] Snapshot<T>(Dictionary<IntPtr, T> entries, bool keepInactive = false,
        Dictionary<IntPtr, T> inactive = null) where T : Component
    {
        var active = new List<T>(entries.Count);
        List<IntPtr> stale = null;
        foreach (var pair in entries)
        {
            if (!TryReadActivity(pair.Value, out bool isActive)) (stale ??= new()).Add(pair.Key);
            else if (isActive) active.Add(pair.Value);
            else if (!keepInactive)
            {
                inactive?.TryAdd(pair.Key, pair.Value);
                (stale ??= new()).Add(pair.Key);
            }
        }
        if (stale != null)
            foreach (var pointer in stale) entries.Remove(pointer);
        return InInstanceIdOrder(active);
    }

    private static T[] InInstanceIdOrder<T>(List<T> active) where T : Component
    {
        var result = active.ToArray();
        if (result.Length > 1)
        {
            var ids = new int[result.Length];
            for (int i = 0; i < result.Length; i++) ids[i] = result[i].GetInstanceID();
            Array.Sort(ids, result);
        }
        return result;
    }

    private static WorldEatingSerpent[] SnapshotActiveSerpents()
    {
        try
        {
            Track(Serpents, Managers.Inst?.kingdom?.Serpent);
            return Snapshot(Serpents);
        }
        catch { return null; } // UnitScanCache can recover with its native query.
    }

    private static Banker[] SnapshotActiveBankers()
    {
        try
        {
            var world = Managers.Inst?.world;
            if (world != null && world.Pointer != IntPtr.Zero)
            {
                if (_seededBankersWorld != world.Pointer)
                {
                    // Hidden bankers do not Update and can reactivate without a new Awake.
                    foreach (var banker in FindActive<Banker>()) Track(Bankers, banker);
                    _seededBankersWorld = world.Pointer;
                }
                return Snapshot(Bankers, keepInactive: true);
            }
        }
        catch { } // A missing or unreadable roster uses the native query.
        return FindActive<Banker>();
    }

    private static Knight[] SnapshotActiveKnights()
    {
        try
        {
            var managers = Managers.Inst;
            var world = managers?.world;
            var kingdom = managers?.kingdom;
            if (world != null && world.Pointer != IntPtr.Zero && kingdom != null)
            {
                if (_seededKnightsWorld != IntPtr.Zero && _seededKnightsWorld != world.Pointer)
                    InactiveKnights.Clear();
                SeedForWorld(Knights, ref _seededKnightsWorld, world.Pointer);
                var roster = CopyRoster(kingdom.Knights);
                if (roster != null)
                    foreach (var knight in roster) ObserveKnight(knight);
                RestoreReactivatedKnights();
                return Snapshot(Knights, inactive: InactiveKnights);
            }
        }
        catch { }
        return FindActive<Knight>();
    }

    // Client Knights can remain disabled when their root reactivates, so neither OnEnable
    // nor Update will observe them. Keep their dormant references outside the active roster.
    private static void RestoreReactivatedKnights()
    {
        List<IntPtr> restoredOrStale = null;
        foreach (var pair in InactiveKnights)
        {
            if (!Knights.ContainsKey(pair.Key) && TryReadActivity(pair.Value, out bool active))
            {
                if (!active) continue;
                Knights.Add(pair.Key, pair.Value);
            }
            (restoredOrStale ??= new()).Add(pair.Key);
        }
        if (restoredOrStale != null)
            foreach (var pointer in restoredOrStale) InactiveKnights.Remove(pointer);
    }

    private static Wall[] SnapshotActiveWalls()
    {
        try
        {
            var managers = Managers.Inst;
            var world = managers?.world;
            var kingdom = managers?.kingdom;
            if (world != null && world.Pointer != IntPtr.Zero && kingdom != null)
            {
                SeedForWorld(Walls, ref _seededWallsWorld, world.Pointer);
                var roster = CopyRoster(kingdom.Walls);
                if (roster != null)
                    foreach (var wall in roster) Track(Walls, wall);
                return Snapshot(Walls);
            }
        }
        catch { }
        return FindActive<Wall>();
    }

    private static Archer[] SnapshotActiveArchers()
    {
        try
        {
            var managers = Managers.Inst;
            var world = managers?.world;
            var kingdom = managers?.kingdom;
            if (world == null || world.Pointer == IntPtr.Zero || kingdom == null) return null;
            if (_seededArchersWorld != world.Pointer)
            {
                if (_seededArchersWorld != IntPtr.Zero) ClearArchers();
                foreach (var archer in FindActive<Archer>()) TrackPooled(Archers, ArchersByRoot, archer);
                _seededArchersWorld = world.Pointer;
            }
            var roster = CopyRoster(kingdom.Archers);
            if (roster != null)
                foreach (var archer in roster) TrackPooled(Archers, ArchersByRoot, archer);

            var active = new List<Archer>(Archers.Count);
            List<(IntPtr Entity, IntPtr Root)> stale = null;
            foreach (var pair in Archers)
            {
                var entry = pair.Value;
                if (IsActive(entry.Entity)) active.Add(entry.Entity);
                else (stale ??= new()).Add((pair.Key, entry.RootPtr));
            }
            if (stale != null)
            {
                foreach (var (entity, root) in stale)
                {
                    RemovePooledEntry(Archers, entity);
                    ArchersByRoot.Remove(root);
                }
            }
            return InInstanceIdOrder(active);
        }
        catch { return null; } // UnitScanCache retains its version-specific native fallback.
    }

    private static void SeedForWorld<T>(Dictionary<IntPtr, T> entries, ref IntPtr seededWorld, IntPtr world)
        where T : Component
    {
        if (seededWorld == world) return;
        if (seededWorld != IntPtr.Zero) entries.Clear();
        foreach (var entity in FindActive<T>()) Track(entries, entity);
        seededWorld = world;
    }

    private static Il2CppReferenceArray<T> CopyRoster<T>(Il2CppSystem.Collections.Generic.ICollection<T> list)
        where T : Component
    {
        int count = list?.Count ?? 0;
        if (count <= 0) return null;
        var copy = new Il2CppReferenceArray<T>(count);
        list.CopyTo(copy, 0);
        return copy;
    }
}
