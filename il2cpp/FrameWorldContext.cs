#if BIE && (IL2CPP || MONO) && !ANDROID
using System;
using UnityEngine;

namespace KingdomEnhancedMod;

/// <summary>Observations shared by the synchronous ModPanel.Update driver.</summary>
internal static class FrameWorldContext
{
    // Unity runs the driver synchronously on its main thread. Keeping the active scope
    // thread-local also prevents a native save worker from consuming a main-thread snapshot.
    [ThreadStatic] private static Snapshot _snapshot;
    [ThreadStatic] private static bool _captured;
    [ThreadStatic] private static Transform _rootLayer;
    [ThreadStatic] private static IntPtr _rootLayerEnginePtr;
    [ThreadStatic] private static GameObject _layerRoot;
    private static int _saveRevision;
    private static string _filename;

    private struct Snapshot
    {
        internal int Frame;
        internal Managers Managers;
        internal World World;
        internal Game Game;
        internal Kingdom Kingdom;
        internal Director Director;
        internal PayableManager Payables;
        internal Transform Layer;
        internal bool LayerActive, BorderLoaded;
        internal int? SceneHandle;
        internal int Biome;
        internal Game.State State;
        internal float Time, Unscaled, Delta, Scale;
        internal bool Online, Authority, Saving;
        internal bool? MainSceneActive;
        internal SaveObservation Save;
        internal int SaveRevision;
    }

    internal readonly record struct SaveStamp(IntPtr Global, IntPtr Prefs, IntPtr Campaign, IntPtr NativeCampaign, IntPtr Island,
        IntPtr World, IntPtr Layer, bool LayerActive, int Slot, int Challenge, int Land, string Filename,
        IntPtr Catalog, int CatalogCount, int CatalogVersion,
        IntPtr Challenges, int ChallengeCount, int ChallengeVersion,
        IntPtr Islands, int IslandCount, int IslandVersion, int Revision);

    internal readonly record struct SaveObservation(GlobalSaveData Global, CampaignSaveData Campaign,
        IslandSaveData Island, SaveStamp Stamp);

    internal readonly struct UpdateScope : IDisposable
    {
        private readonly bool _owner;

        internal UpdateScope(bool owner) => _owner = owner;

        public void Dispose()
        {
            if (!_owner) return;
            _captured = false;
            _snapshot = default;
        }
    }

    internal static UpdateScope Capture()
    {
        int frame = Read(Il2CppFastRead.FrameCount, -1);
        if (_captured && frame >= 0 && frame == _snapshot.Frame) return default;
        _captured = false;
        _snapshot = default;
        try
        {
            if (frame < 0) return default;
            int revision = System.Threading.Volatile.Read(ref _saveRevision);
            var network = Il2CppFastRead.NetworkSource();
            var managers = Read(static () => Live(Il2CppFastRead.ManagersInst()));
            var world = Read(managers, static m => Live(m.world));
            var layer = Read(world, static w => Live(w.gameLayer));
            var root = Read(layer, LiveLayerRoot);
            if (ReferenceEquals(layer, null)) ClearLayerRoot();
            var game = Read(managers, static m => Live(m.game));
            var kingdom = Read(managers, static m => Live(m.kingdom));
            bool layerActive = Read(root, Il2CppFastRead.ActiveInHierarchy);
            var snapshot = new Snapshot
            {
                Frame = frame,
                Managers = managers,
                World = world,
                Game = game,
                Kingdom = kingdom,
                Director = Read(managers, static m => Live(m.director)),
                Payables = Read(managers, static m => Live(m.payables)),
                Layer = layer,
                LayerActive = layerActive,
                SceneHandle = Read(root, static r => (int?)Il2CppFastRead.SceneHandle(r)),
                Biome = Read((frame, network), static key => Il2CppFastRead.BiomeIndex(key.frame, key.network), -1),
                BorderLoaded = Read(kingdom, Il2CppFastRead.KingdomHasBorderLoaded),
                State = Read(game, Il2CppFastRead.GameState, Game.State.Quitting),
                Time = Read(Il2CppFastRead.TimeNow),
                Unscaled = Read(Il2CppFastRead.UnscaledTimeNow),
                Delta = Read(Il2CppFastRead.DeltaTime),
                Scale = Read(Il2CppFastRead.TimeScale),
                Online = Read((frame, network), static key => Il2CppFastRead.IsOnline(key.frame, key.network), true),
                Authority = Read((frame, network), static key => Il2CppFastRead.HasWorldAuth(key.frame, key.network)),
                Saving = Read(Il2CppFastRead.IsSavingGame, true),
                Save = CaptureSave(world, layer, layerActive, revision),
                SaveRevision = revision
            };
            if (revision != System.Threading.Volatile.Read(ref _saveRevision)) return default;
            _snapshot = snapshot;
            _captured = true;
        }
        catch
        {
            // An unavailable frame clock or a type initialization failure leaves reads live.
            _snapshot = default;
        }

        return new UpdateScope(_captured);
    }

    private static SaveObservation CaptureSave(World world, Transform layer, bool layerActive, int revision)
    {
        var global = Read(static () => GlobalSaveData._loaded);
        var campaign = Read(global, static _ => CampaignSaveData.current);
        // Save metadata is one proof. A partially read catalog must never enable a cache hit.
        // Read _islands directly by currentLand; campaign.CurrentIsland mutates empty slots via TryExpandIslandsArray.
        try
        {
            if (global == null || campaign == null) return default;
            var islands = campaign._islands;
            int land = campaign.currentLand;
            if (islands == null) return default;
#if MONO
            int count = islands.Count;
#else
            int count = islands._size;
#endif
            if (land < 0 || land >= count) return default;
#if MONO
            var island = islands[land];
#elif FRAME_WATCH_HOST
            var island = land == 0 ? islands.Item0 : null; // The host fixture exposes one slot.
#else
            // The generated indexer invokes native List<T>.get_Item directly.
            var island = islands[land];
#endif
            if (island == null) return default;
            var catalog = global.campaigns;
            var challenges = global.challenges;
            _filename = Il2CppFastRead.GlobalSaveFilename(_filename);
#if MONO
            var stamp = new SaveStamp(global.Pointer, global.prefs?.Pointer ?? IntPtr.Zero, campaign.Pointer,
                global.GetCurrentCampaign()?.Pointer ?? IntPtr.Zero, island.Pointer,
                world?.Pointer ?? IntPtr.Zero, layer?.Pointer ?? IntPtr.Zero, layerActive,
                global._currentCampaign, global._currentChallenge, island.land, _filename,
                catalog?.Pointer ?? IntPtr.Zero, catalog?.Count ?? -1,
                catalog == null ? -1 : MonoListVersion<CampaignSaveData>.Read(catalog),
                challenges?.Pointer ?? IntPtr.Zero, challenges?.Count ?? -1,
                challenges == null ? -1 : MonoListVersion<CampaignSaveData>.Read(challenges),
                islands.Pointer, count, MonoListVersion<IslandSaveData>.Read(islands), revision);
#else
            var stamp = new SaveStamp(global.Pointer, global.prefs?.Pointer ?? IntPtr.Zero, campaign.Pointer,
                global.GetCurrentCampaign()?.Pointer ?? IntPtr.Zero, island.Pointer,
                world?.Pointer ?? IntPtr.Zero, layer?.Pointer ?? IntPtr.Zero, layerActive,
                global._currentCampaign, global._currentChallenge, island.land, _filename,
                catalog?.Pointer ?? IntPtr.Zero, catalog?._size ?? -1, catalog?._version ?? -1,
                challenges?.Pointer ?? IntPtr.Zero, challenges?._size ?? -1, challenges?._version ?? -1,
                islands.Pointer, count, islands._version, revision);
#endif
            return new SaveObservation(global, campaign, island, stamp);
        }
        catch { return default; }
    }

    // Native save/load callbacks can run reentrantly during Update. Subsequent observations then
    // use immediate reads, and persistent identities must be resolved again on the next capture.
    internal static void InvalidateSave()
    {
        System.Threading.Interlocked.Increment(ref _saveRevision);
        _captured = false;
        _snapshot = default;
    }

    internal static bool TryGetSave(out SaveObservation save)
    {
        save = default;
        int revision = System.Threading.Volatile.Read(ref _saveRevision);
        if (!_captured || _snapshot.SaveRevision != revision) return false;
        save = _snapshot.Save;
        return save.Stamp.Global != IntPtr.Zero && save.Stamp.Campaign != IntPtr.Zero
            && save.Stamp.Island != IntPtr.Zero && save.Stamp.Catalog != IntPtr.Zero
            && save.Stamp.Revision == revision;
    }

    internal static GameObject LiveLayerRoot(Transform layer)
    {
        if (!Il2CppFastRead.IsLive(layer)) return null;
        IntPtr engine = layer.m_CachedPtr;
        if (engine != IntPtr.Zero && engine == _rootLayerEnginePtr
            && _rootLayer?.Pointer == layer.Pointer && Il2CppFastRead.IsLive(_layerRoot))
            return _layerRoot;
        ClearLayerRoot();
        var root = Live(layer.gameObject);
        if (engine != IntPtr.Zero && !ReferenceEquals(root, null))
        {
            _rootLayer = layer;
            _rootLayerEnginePtr = engine;
            _layerRoot = root;
        }
        return root;
    }

    private static void ClearLayerRoot()
    {
        _rootLayer = null;
        _rootLayerEnginePtr = IntPtr.Zero;
        _layerRoot = null;
    }

    private static T Live<T>(T value) where T : UnityEngine.Object
        => Il2CppFastRead.IsLive(value) ? value : null;

    private static TResult Read<TResult>(Func<TResult> read, TResult fallback = default)
    {
        try { return read(); } catch { return fallback; }
    }

    private static TResult Read<T, TResult>(T value, Func<T, TResult> read, TResult fallback = default) where T : class
    {
        try { return value != null ? read(value) : fallback; } catch { return fallback; }
    }

    private static TResult Read<T, TResult>((int frame, T network) key, Func<(int frame, T network), TResult> read, TResult fallback = default) where T : struct
    {
        try { return read(key); } catch { return fallback; }
    }

    internal static bool Uses(Managers managers) => _captured && Il2CppFastRead.IsLive(managers)
        && _snapshot.Managers?.Pointer == managers.Pointer;

    internal static int Frame => _captured ? _snapshot.Frame : -1;
    internal static int FrameCount => _captured ? _snapshot.Frame : Il2CppFastRead.FrameCount();
    internal static float TimeNow => _captured ? _snapshot.Time : Il2CppFastRead.TimeNow();
    internal static float UnscaledTime => _captured ? _snapshot.Unscaled : Il2CppFastRead.UnscaledTimeNow();
    internal static float DeltaTime => _captured ? _snapshot.Delta : Il2CppFastRead.DeltaTime();
    internal static float TimeScale => _captured ? _snapshot.Scale : Il2CppFastRead.TimeScale();
    internal static Managers Managers => _captured ? _snapshot.Managers : Read(static () => Live(Il2CppFastRead.ManagersInst()));
    internal static World World => _captured ? _snapshot.World : Read(Managers, static m => Live(m.world));
    internal static Game Game => _captured ? _snapshot.Game : Read(Managers, static m => Live(m.game));
    internal static Kingdom Kingdom => _captured ? _snapshot.Kingdom : Read(Managers, static m => Live(m.kingdom));
    internal static Director Director => _captured ? _snapshot.Director : Read(Managers, static m => Live(m.director));
    internal static Transform Layer => _captured ? _snapshot.Layer : Read(World, static w => Live(w.gameLayer));
    internal static int Biome => _captured ? _snapshot.Biome : Il2CppFastRead.BiomeIndex();
    internal static Game.State State => _captured ? _snapshot.State : Read(Game, static g => g.state, Game.State.Quitting);
    internal static bool IsOnline => _captured ? _snapshot.Online : Read(static () => NetworkBigBoss.IsOnline, true);
    internal static bool HasWorldAuth => _captured ? _snapshot.Authority : Read(static () => NetworkBigBoss.HasWorldAuth);
    internal static bool IsMainSceneActive
    {
        get
        {
            if (!_captured) return Il2CppFastRead.IsMainSceneActive();
            return _snapshot.MainSceneActive ??= Il2CppFastRead.IsMainSceneActive();
        }
    }
    internal static bool IsSavingGame => _captured ? _snapshot.Saving : Read(static () => IslandSaveData.isSavingGame, true);

    internal static bool TryGetArcherContext(out IntPtr world, out IntPtr layer, out int scene)
    {
        if (!_captured || !_snapshot.SceneHandle.HasValue)
            return ArcherOptionsScope.TryGetContext(out world, out layer, out scene);
        world = _snapshot.World?.Pointer ?? IntPtr.Zero;
        layer = _snapshot.Layer?.Pointer ?? IntPtr.Zero;
        scene = _snapshot.SceneHandle.Value;
        return world != IntPtr.Zero && layer != IntPtr.Zero && _snapshot.LayerActive && ArcherOptionsScope.IsActive;
    }

    internal static bool TryGetShopContext(out Kingdom kingdom, out Transform layer)
    {
        kingdom = _snapshot.Kingdom;
        layer = _snapshot.Layer;
        return !ReferenceEquals(_snapshot.Game, null) && !ReferenceEquals(_snapshot.Payables, null)
            && !ReferenceEquals(kingdom, null) && !ReferenceEquals(layer, null) && _snapshot.BorderLoaded;
    }

    internal static bool LayerActive(Transform layer)
    {
        if (!Il2CppFastRead.IsLive(layer)) return false;
        if (_captured && _snapshot.Layer?.Pointer == layer.Pointer) return _snapshot.LayerActive;
        var root = LiveLayerRoot(layer);
        return Il2CppFastRead.IsLive(root) && Il2CppFastRead.ActiveInHierarchy(root);
    }

    internal static int SceneHandle(Transform layer)
        => _captured && _snapshot.SceneHandle is int scene && _snapshot.Layer?.Pointer == layer?.Pointer
            ? scene : LiveSceneHandle(layer);

    internal static int LiveSceneHandle(Transform layer)
    {
        var root = LiveLayerRoot(layer);
        if (!Il2CppFastRead.IsLive(root)) throw new InvalidOperationException("World layer root is unavailable");
        return Il2CppFastRead.SceneHandle(root);
    }
}
#endif
