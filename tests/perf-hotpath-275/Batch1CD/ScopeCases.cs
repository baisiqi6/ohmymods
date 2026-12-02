using KingdomEnhancedMod;
using UnityEngine;

namespace PerfHotpath;

public static class ScopeCases
{
    public static void Run()
    {
        var token = typeof(OptionalQoLScope).GetField("FrameTokenProvider", Check.Static)
            ?? throw new Exception("per-frame token seam is missing");
        var invalidate = typeof(OptionalQoLScope).GetMethod("InvalidateFrameCache", Check.Static)!;
        int frame = 1;
        token.SetValue(null, (Func<int>)(() => frame));
        try
        {
            BiomeHolder.Inst = new BiomeHolder();
            Managers.Inst = null;
            Check.Equal(true, OptionalQoLScope.IsActive, "biome scope independent of Managers");
            Check.Equal(true, OptionalQoLScope.IsActive, "positive biome cache");
            Check.Equal(1, BiomeHolder.Inst.Reads, "one biome read");
            ModConfig.Enabled.Value = false;
            Check.Equal(false, OptionalQoLScope.IsActive, "master toggle read live");

            var root = Layer(10, 7);
            var child = Layer(20, 7);
            child.Parent = root;
            var world = new World { Pointer = 1, gameLayer = root };
            var game = new Game();
            Managers.Inst = new Managers { world = world, game = game };
            Check.Equal(true, OptionalQoLScope.IsCurrent(child), "ownership independent of master toggle");
            ModConfig.Enabled.Value = true;
            Check.Equal(false, ArcherOptionsScope.IsActive, "initial false game state");
            game.Playing = true;
            Check.Equal(true, ArcherOptionsScope.TryGetContext(out _, out var layer, out var scene), "positive game state within same frame");
            Check.Equal((nint)10, layer, "original layer pointer");
            Check.Equal(7, scene, "original scene");
            Check.Equal(1, root.RootReads, "scope and archer context share root reads");
            Check.Equal(1, child.RootReads, "component root read once per ownership check");
            Check.Equal(2, game.Reads, "positive game state cached across calls");

            world.gameLayer = Layer(11, 8);
            Check.Equal(true, ArcherOptionsScope.TryGetContext(out _, out layer, out scene), "replacement layer detected in same frame");
            Check.Equal((nint)11, layer, "replacement layer pointer");
            Check.Equal(8, scene, "replacement scene");
            Check.Equal(false, OptionalQoLScope.IsCurrent(child), "old root loses ownership immediately");
            Check.Equal(2, game.Reads, "same frame uses positive game cache");

            // Same-frame replacement world with non-playing state/invalid biome must invalidate cached positives.
            Managers.Inst.world = new World { Pointer = 2, gameLayer = Layer(12, 9) };
            game.Playing = false;
            BiomeHolder.Inst.Index = -1;
            Check.Equal(false, ArcherOptionsScope.TryGetContext(out _, out _, out _), "replacement world invalidates prior-world positive scope");
            Managers.Inst.world = world;
            BiomeHolder.Inst.Index = 0;
            game.Playing = true;
            Check.Equal(true, ArcherOptionsScope.TryGetContext(out _, out _, out _), "restored world re-warms scope");

            game.Playing = false;
            BiomeHolder.Inst.Index = -1;
            invalidate.Invoke(null, null);
            Check.Equal(false, ArcherOptionsScope.IsActive, "level load invalidates positive biome cache");
            BiomeHolder.Inst.Index = 0;
            Check.Equal(false, ArcherOptionsScope.IsActive, "invalid biome was not cached and game cache was invalidated");
            game.Playing = true;
            Check.Equal(true, ArcherOptionsScope.IsActive, "negative game state was not cached");
            frame++;
            game.Playing = false;
            Check.Equal(false, ArcherOptionsScope.IsActive, "new frame reads game state again");
        }
        finally
        {
            token.SetValue(null, null);
            invalidate.Invoke(null, null);
            Managers.Inst = null;
        }
    }

    private static Transform Layer(nint pointer, int scene) => new()
    {
        Pointer = pointer, gameObject = new() { scene = new Scene { handle = scene } }
    };
}
