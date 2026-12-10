using System;
using KingdomEnhancedMod;
using UnityEngine;

internal static class FrameWorldContextTests
{
    internal static void Run()
    {
        var first = new World { gameLayer = new Transform() };
        var second = new World { gameLayer = new Transform() };
        Managers.Inst = new() { world = first, game = new Game(), FailDirector = true };
        var firstIsland = new IslandSaveData();
        var campaign = new CampaignSaveData(firstIsland);
        CampaignSaveData.current = campaign;
        GlobalSaveData._loaded = new();

        Check(ReferenceEquals(FrameWorldContext.Layer, first.gameLayer), "uncaptured reads are live");
        using (FrameWorldContext.Capture())
            Check(first.gameLayer.RootReads == 1, "first capture resolves the layer root");
        Il2CppFastRead.TestFrame++;
        using (FrameWorldContext.Capture())
            Check(first.gameLayer.RootReads == 1, "another frame with the same layer reuses its root");
        Il2CppFastRead.TestFrame = 24;
        int networkReads = Il2CppFastRead.NetworkReads;
        int sceneReads = Il2CppFastRead.MainSceneReads;
        FrameWorldContext.SaveStamp before;
        using (FrameWorldContext.Capture())
        {
            Check(FrameWorldContext.Frame == 24, "capture exposes its frame");
            Check(Il2CppFastRead.NetworkReads == networkReads + 1, "capture shares one native network stamp");
            Check(FrameWorldContext.IsMainSceneActive && FrameWorldContext.IsMainSceneActive
                && Il2CppFastRead.MainSceneReads == sceneReads + 1, "scene consumers share one observation");
            Check(FrameWorldContext.Director == null && FrameWorldContext.State == Game.State.Playing,
                "one unreadable manager does not poison unrelated fields");
            Check(FrameWorldContext.TryGetSave(out var save), "exact save observation");
            before = save.Stamp;
            Check(before.Layer == first.gameLayer.Pointer, "save proof carries world/layer");
            Managers.Inst.world = second;
            Check(ReferenceEquals(FrameWorldContext.Layer, first.gameLayer), "driver sees one observation");
        }

        Il2CppFastRead.TestFrame++;
        Check(FrameWorldContext.Frame == -1 && ReferenceEquals(FrameWorldContext.Layer, second.gameLayer),
            "next frame before Capture reads the replacement layer");
        Check(!FrameWorldContext.TryGetSave(out _), "expired save data cannot be reused");

        using (FrameWorldContext.Capture())
        {
            Check(second.gameLayer.RootReads == 1, "replacement layer resolves its own root");
            Check(FrameWorldContext.TryGetSave(out var save) && before != save.Stamp,
                "replacing world/layer invalidates an unchanged save catalog");
            before = save.Stamp;
            CampaignSaveData.current = new CampaignSaveData(firstIsland);
            FrameWorldContext.InvalidateSave();
            Check(!FrameWorldContext.TryGetSave(out _), "save callback expires capture immediately");
        }

        using (FrameWorldContext.Capture())
        {
            Check(FrameWorldContext.TryGetSave(out var save) && before != save.Stamp
                && save.Stamp.Campaign == CampaignSaveData.current.Pointer,
                "same island in a replacement campaign requires a new binding");
            before = save.Stamp;
        }
        GlobalSaveData._loaded.campaigns._size++;
        using (FrameWorldContext.Capture())
        {
            Check(FrameWorldContext.TryGetSave(out var save) && before != save.Stamp,
                "catalog count alone invalidates binding");
            before = save.Stamp;
        }
        CampaignSaveData.current.SetIsland(new IslandSaveData());
        using (FrameWorldContext.Capture())
            Check(FrameWorldContext.TryGetSave(out var save) && before != save.Stamp,
                "replaced island alone invalidates binding");

        // Regression for Astra P1: CaptureSave must never invoke mutating CurrentIsland getter or treat cleared slots as valid.
        CampaignSaveData.current.SetIsland(null);
        using (FrameWorldContext.Capture())
            Check(!FrameWorldContext.TryGetSave(out _), "empty island slot produces invalid save without mutating");
        CampaignSaveData.current.SetIsland(new IslandSaveData());
        CampaignSaveData.current.currentLand = 5;
        using (FrameWorldContext.Capture())
            Check(!FrameWorldContext.TryGetSave(out _), "out-of-range currentLand produces invalid save");
        CampaignSaveData.current.currentLand = 0;

        Il2CppFastRead.FailScene = true;
        using (FrameWorldContext.Capture())
        {
            Check(!FrameWorldContext.TryGetArcherContext(out _, out _, out _),
                "unreadable scene does not become a zero scene identity");
            Il2CppFastRead.FailScene = false;
            Check(FrameWorldContext.SceneHandle(second.gameLayer) == 1,
                "isolated scene failure allows a live read");
        }
        Managers.Inst.FailDirector = false;

        // A different native layer behind the same wrapper must not reuse the old root.
        second.gameLayer.ReplaceEngineObject();
        using (FrameWorldContext.Capture())
            Check(second.gameLayer.RootReads == 2, "changed layer engine pointer invalidates its root");

        // The native reads are host substitutes. Exercise the production scope and its dirty key
        // over a stable world once the static method-group delegates and generic call sites are warm.
        Sample();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        Sample();
        Check(GC.GetAllocatedBytesForCurrentThread() == bytes, "capturing a stable observation is allocation-free");
    }

    private static void Sample()
    {
        for (int i = 0; i < 100; i++)
        {
            using var scope = FrameWorldContext.Capture();
            FrameWorldContext.TryGetSave(out _);
        }
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
    }
}

// Minimal substitutes for the native context boundary. The tests use the linked production capture.
namespace UnityEngine
{
    internal class Object
    {
        private static int _next;
        internal IntPtr Pointer { get; } = new(++_next);
        internal IntPtr m_CachedPtr { get; set; }
        internal Object() => m_CachedPtr = Pointer;
    }

    internal sealed class GameObject : Object { }
    internal sealed class Transform : Object
    {
        private GameObject _root = new();
        internal int RootReads;
        internal GameObject gameObject { get { RootReads++; return _root; } }
        internal void ReplaceEngineObject()
        {
            _root = new();
            m_CachedPtr = _root.Pointer;
        }
    }
}

internal sealed class Managers : UnityEngine.Object
{
    internal static Managers Inst;
    internal Game game;
    internal World world;
    internal bool FailDirector;
    internal Kingdom kingdom { get; } = new();
    internal PayableManager payables { get; } = new();
    internal Director director => FailDirector ? throw new InvalidOperationException("unavailable") : null;
}
internal sealed class World : UnityEngine.Object { internal Transform gameLayer; }
internal sealed class Game : UnityEngine.Object
{
    internal enum State { Playing, Quitting }
    internal State state => State.Playing;
}
internal sealed class Kingdom : UnityEngine.Object { internal bool HasBorderLoaded => true; }
internal sealed class Director : UnityEngine.Object { }
internal sealed class PayableManager : UnityEngine.Object { }
internal sealed class BiomeHolder : UnityEngine.Object
{
    internal static BiomeHolder Inst { get; } = new();
    internal int BiomeIndex => 5;
}
internal sealed class GlobalSaveData : UnityEngine.Object
{
    internal static GlobalSaveData _loaded;
    internal UnityEngine.Object prefs { get; } = new();
    internal int _currentCampaign => 0;
    internal int _currentChallenge => 0;
    internal NativeList campaigns { get; } = new();
    internal NativeList challenges { get; } = new();
    internal CampaignSaveData GetCurrentCampaign() => CampaignSaveData.current;
}
internal sealed class NativeList : UnityEngine.Object
{
    internal int _size = 1;
    internal int _version => 1;
    internal IslandSaveData[] _items = new IslandSaveData[1];
    internal IslandSaveData Item0 { get => _items[0]; set => _items[0] = value; }
}
internal sealed class CampaignSaveData : UnityEngine.Object
{
    internal static CampaignSaveData current;
    internal int currentLand;
    internal IslandSaveData CurrentIsland => throw new InvalidOperationException("CaptureSave must not call mutating CurrentIsland getter");
    internal NativeList _islands { get; } = new();
    internal CampaignSaveData(IslandSaveData island) => _islands.Item0 = island;
    internal void SetIsland(IslandSaveData island) => _islands.Item0 = island;
}
internal sealed class IslandSaveData : UnityEngine.Object
{
    internal static bool isSavingGame => false;
    internal int land => 1;
}
internal static class NetworkBigBoss
{
    internal static bool IsOnline => false;
    internal static bool HasWorldAuth => true;
}
internal static class ArcherOptionsScope
{
    internal static bool IsActive => true;
    internal static bool TryGetContext(out IntPtr world, out IntPtr layer, out int scene)
    {
        world = layer = IntPtr.Zero;
        scene = 0;
        return false;
    }
}
internal static class Il2CppFastRead
{
    internal static int TestFrame = 24;
    internal static bool FailScene;
    internal static Managers ManagersInst() => Managers.Inst;
    internal static int FrameCount() => TestFrame;
    internal readonly record struct NetworkStamp;
    internal static int NetworkReads, MainSceneReads;
    internal static NetworkStamp NetworkSource() { NetworkReads++; return default; }
    internal static int BiomeIndex() => 5;
    internal static int BiomeIndex(int frame, NetworkStamp source) => BiomeIndex();
    internal static bool IsOnline(int frame, NetworkStamp source) => IsOnline();
    internal static bool HasWorldAuth(int frame, NetworkStamp source) => HasWorldAuth();
    internal static bool IsMainSceneActive() { MainSceneReads++; return true; }
    internal static bool KingdomHasBorderLoaded(Kingdom kingdom) => kingdom.HasBorderLoaded;
    internal static Game.State GameState(Game game) => game.state;
    internal static bool IsOnline() => NetworkBigBoss.IsOnline;
    internal static bool HasWorldAuth() => NetworkBigBoss.HasWorldAuth;
    internal static bool IsSavingGame() => IslandSaveData.isSavingGame;

    internal static bool IsLive(UnityEngine.Object value) => value != null;
    internal static bool ActiveInHierarchy(GameObject value) => true;
    internal static int SceneHandle(GameObject value)
        => FailScene ? throw new InvalidOperationException("scene is not ready") : 1;
    internal static float TimeNow() => 1f;
    internal static float UnscaledTimeNow() => 1f;
    internal static float DeltaTime() => 0.016f;
    internal static float TimeScale() => 1f;
    internal static string GlobalSaveFilename(string cached) => "test";
}
