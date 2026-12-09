using System;
using KingdomEnhancedMod;
using UnityEngine;

internal static class Program
{
    private static int _worldId;

    private static int Main()
    {
        (string Name, Action Test)[] tests =
        {
            ("width deadzone, difficulty and cap", WidthMultiplier),
            ("interval bounds and invalid inputs", ScaledInterval),
            ("growth, bare edge and first yield policy", TickPolicy),
            ("winter, drought, authority and mod gates", WorldGates),
            ("mature full-neighbor grass keeps its native schedule", MatureGrass),
            ("interval is leased for one native call", NormalReturn),
            ("nested child has its own lease and the same pointer cannot compound", NestedGrass),
            ("native exception restores the interval and is preserved", NativeFailure),
            ("failed restoration retries before any new baseline is read", RestoreRetry),
            ("pending restoration drains before disabled and winter gates", RestoreBeforeGates),
            ("throwing setter and logger leave native execution at the original interval", ApplyFailure),
            ("foreign interval changes survive finalization", ForeignWrite),
            ("cached width refreshes after one second and only logs changes", WidthCache),
            ("world switch invalidates cache with a pooled grass instance", WorldSwitch)
        };
        int failed = 0;
        foreach (var (name, test) in tests)
        {
            try { test(); Console.WriteLine($"PASS {name}"); }
            catch (Exception error)
            {
                failed++;
                Console.Error.WriteLine($"FAIL {name}: {error}");
            }
        }
        Console.WriteLine($"Grass spread: {tests.Length - failed}/{tests.Length} passed");
        return failed == 0 ? 0 : 1;
    }

    private static void WidthMultiplier()
    {
        Equal(1f, GrassSpreadPolicy.ComputeWidthMultiplier(230f, 200f, 0));
        Equal(1.2f, GrassSpreadPolicy.ComputeWidthMultiplier(240f, 200f, 0));
        Equal(2f, GrassSpreadPolicy.ComputeWidthMultiplier(500f, 200f, 50));
        Equal(5f, GrassSpreadPolicy.ComputeWidthMultiplier(1200f, 200f, 0));
        Equal(4f, MerchantSpeedPolicy.ComputeWidthMultiplier(1200f, 200f, 0));
        Equal(1f, GrassSpreadPolicy.ComputeWidthMultiplier(float.PositiveInfinity, 200f, 0));
        Equal(1f, GrassSpreadPolicy.ComputeWidthMultiplier(1200f, 99f, 0));
    }

    private static void ScaledInterval()
    {
        Equal(3f, GrassSpreadPolicy.ComputeScaledInterval(15f, 9f));
        Equal(0.5f, GrassSpreadPolicy.ComputeScaledInterval(1f, 5f));
        Equal(0.25f, GrassSpreadPolicy.ComputeScaledInterval(0.25f, 5f));
        Equal(15f, GrassSpreadPolicy.ComputeScaledInterval(15f, 1f));
        Equal(15f, GrassSpreadPolicy.ComputeScaledInterval(15f, -1f));
        Equal(15f, GrassSpreadPolicy.ComputeScaledInterval(15f, float.PositiveInfinity));
        Equal(15f, GrassSpreadPolicy.ComputeScaledInterval(15f, float.NaN));
        Equal(-2f, GrassSpreadPolicy.ComputeScaledInterval(-2f, 5f));
        Equal(0f, GrassSpreadPolicy.ComputeScaledInterval(0f, 5f));
        Equal(float.NaN, GrassSpreadPolicy.ComputeScaledInterval(float.NaN, 5f));
    }

    private static void TickPolicy()
    {
        bool Tick(int state, int stage, bool left, bool right, float multiplier = 5f)
            => GrassSpreadPolicy.ShouldAccelerateTick(true, true, false, multiplier, state, stage, 7, left, right);
        Equal(true, Tick(0, 7, true, true));
        Equal(true, Tick(1, 6, true, true));
        Equal(true, Tick(1, 7, false, true));
        Equal(true, Tick(1, 7, true, false));
        Equal(false, Tick(1, 7, true, true));
        Equal(true, Tick(2, 6, true, true));
        Equal(true, Tick(2, 7, false, true));
        Equal(true, Tick(2, 7, true, false));
        Equal(false, Tick(2, 7, true, true));
        Equal(false, Tick(3, 0, false, false));
        Equal(false, Tick(-1, 0, false, false));
        Equal(false, Tick(0, 0, false, false, float.NaN));
        Equal(false, Tick(0, 0, false, false, float.PositiveInfinity));
        Equal(false, Tick(0, 0, false, false, 1f));
        Equal(false, GrassSpreadPolicy.ShouldAccelerateTick(false, true, false, 5f, 0, 0, 7, false, false));
        Equal(false, GrassSpreadPolicy.ShouldAccelerateTick(true, false, false, 5f, 0, 0, 7, false, false));
        Equal(false, GrassSpreadPolicy.ShouldAccelerateTick(true, true, true, 5f, 0, 0, 7, false, false));
    }

    private static void WorldGates()
    {
        SetWorld();
        var grass = new Grass();
        foreach (string season in new[] { "winter", "Egypt drought" })
        {
            // Both seasons use the game's IsWinter flag.
            Managers.Inst.world.IsWinter = true;
            Equal(15f, Step(grass, 0), season);
            Equal(15f, Step(grass, 1), season);
            Equal(15f, Step(grass, 2), season);
        }
        Managers.Inst.world.IsWinter = false;
        NetworkBigBoss.HasWorldAuth = false;
        Equal(15f, Step(grass));
        NetworkBigBoss.HasWorldAuth = true;
        ModConfig.Enabled.Value = false;
        Equal(15f, Step(grass));
        ModConfig.Enabled.Value = true;
        Managers.Inst.world = null;
        Equal(15f, Step(grass));
        Equal(0, PatchEconomy_MerchantSpeed.Reads);
        Equal(0, grass.Writes);
    }

    private static void MatureGrass()
    {
        SetWorld();
        var grass = new Grass { _stage = Grass.STAGE_MAX, _leftPatch = new Grass(), _rightPatch = new Grass() };
        Equal(15f, Step(grass, 1));
        Equal(15f, Step(grass, 2), "subsequent loop ticks on mature interior grass stay native");
        Equal(2, grass.Reads, "only the simulated native reads");
        Equal(0, grass.Writes);
        Equal(0, PatchEconomy_MerchantSpeed.Reads);
        Equal(3f, Step(grass, 0), "initial randomized wait");
        grass._rightPatch = null;
        Equal(3f, Step(grass, 1), "mature grass at a bare edge (state 1)");
        Equal(3f, Step(grass, 2), "mature grass at a bare edge (state 2)");
    }

    private static void NormalReturn()
    {
        SetWorld();
        var grass = new Grass();
        // Verify full native coroutine progression: 0 (initial random wait) -> 1 (first loop) -> 2 -> 2.
        Equal(3f, Step(grass, 0), "state 0 initial wait");
        Equal(15f, grass.updateInterval);
        Equal(3f, Step(grass, 1), "state 1 first loop tick");
        Equal(15f, grass.updateInterval);
        Equal(3f, Step(grass, 2), "state 2 second loop tick");
        Equal(15f, grass.updateInterval);
        grass._stage = Grass.STAGE_MAX;
        grass._leftPatch = new Grass();
        Equal(3f, Step(grass, 2), "state 2 still accelerates while right edge is bare");
        Equal(15f, grass.updateInterval);
        grass._rightPatch = new Grass();
        Equal(15f, Step(grass, 2), "state 2 returns to native 15s once mature with both neighbors");
        Equal(8, grass.Writes);
    }

    private static void NestedGrass()
    {
        SetWorld();
        var parent = new Grass();
        var child = new Grass();
        Equal(3f, Step(parent, duringMove: () =>
        {
            Equal(3f, Step(parent));
            Equal(1, parent.Writes, "reentry cannot take or release the outer lease");
            Equal(3f, Step(child, 0), "Expand starts the child coroutine synchronously");
            Equal(15f, child.updateInterval);
            Equal(3f, parent.updateInterval);
        }));
        Equal(15f, parent.updateInterval);
        Equal(2, parent.Writes);
    }

    private static void NativeFailure()
    {
        SetWorld();
        var grass = new Grass();
        var nativeError = new InvalidOperationException("simulated MoveNext failure");
        Equal(3f, Step(grass, nativeError: nativeError));
        Equal(15f, grass.updateInterval);
    }

    private static void RestoreRetry()
    {
        SetWorld();
        var grass = new Grass();
        var log = KingdomEnhancedPlugin.Instance.LogSource;
        int warnings = log.Warnings.Count;
        grass.BeforeWrite = value =>
        {
            if (value == 15f) throw new InvalidOperationException("restore unavailable");
        };
        Equal(3f, Step(grass));
        Equal(3f, grass.updateInterval, "failed restore retains ownership");
        Equal(3f, Step(grass), "the lowered value cannot be treated as a baseline");
        Equal(1, grass.Writes);
        Equal(warnings + 1, log.Warnings.Count);
        grass.BeforeWrite = null;
        Equal(3f, Step(grass), "retry returns to 15s before a new lease");
        Equal(15f, grass.updateInterval);
        Equal(4, grass.Writes);
    }

    private static void RestoreBeforeGates()
    {
        SetWorld();
        var grass = new Grass();
        int readsDuringMove = 0;
        Equal(3f, Step(grass, duringMove: () =>
        {
            // Let the simulated native read succeed before failing the Finalizer's read.
            grass.BeforeRead = () =>
            {
                if (++readsDuringMove > 1) throw new InvalidOperationException("restore read unavailable");
            };
        }));
        grass.BeforeRead = null;
        ModConfig.Enabled.Value = false;
        Managers.Inst.world.IsWinter = true;
        var other = new Grass();
        Equal(15f, Step(other), "the next callback drains pending leases before checking eligibility");
        Equal(15f, grass.updateInterval);
        Equal(0, other.Writes);
    }

    private static void ApplyFailure()
    {
        SetWorld();
        var grass = new Grass();
        var log = KingdomEnhancedPlugin.Instance.LogSource;
        log.ThrowOnWarning = true;
        grass.AfterWrite = value =>
        {
            if (value == 3f) throw new InvalidOperationException("setter failed after writing");
        };
        try
        {
            Equal(15f, Step(grass));
            Equal(15f, grass.updateInterval);
            Equal(2, grass.Writes);
        }
        finally { log.ThrowOnWarning = false; }
    }

    private static void ForeignWrite()
    {
        SetWorld();
        var grass = new Grass();
        Equal(8f, Step(grass, duringMove: () => grass.updateInterval = 8f));
        Equal(8f, grass.updateInterval);
    }

    private static void WidthCache()
    {
        SetWorld();
        var grass = new Grass();
        var infos = KingdomEnhancedPlugin.Instance.LogSource.Infos;
        int before = infos.Count;
        Equal(3f, Step(grass));
        PatchEconomy_MerchantSpeed.Width = 400f;
        Time.unscaledTime = 0.99f;
        Equal(3f, Step(grass));
        Equal(1, PatchEconomy_MerchantSpeed.Reads);
        Time.unscaledTime = 1f;
        Equal(7.5f, Step(grass));
        Time.unscaledTime = 2f;
        Equal(7.5f, Step(grass));
        Equal(3, PatchEconomy_MerchantSpeed.Reads);
        Equal(before + 2, infos.Count);
        Equal(true, infos[before].StartsWith("[GrassSpread] "));
    }

    private static void WorldSwitch()
    {
        SetWorld();
        var pooledGrass = new Grass();
        Equal(3f, Step(pooledGrass));
        Managers.Inst.world = NewWorld();
        PatchEconomy_MerchantSpeed.Width = 200f;
        Equal(15f, Step(pooledGrass, 0));
        Equal(2, PatchEconomy_MerchantSpeed.Reads);
        Equal(2, pooledGrass.Writes);
    }

    private static float Step(Grass grass, int state = 1, Action duringMove = null, Exception nativeError = null)
    {
        var iterator = new Grass._GrassUpdate_d__25 { __1__state = state, __4__this = grass };
        PatchWorld_GrassSpread.Prefix(iterator, out var lease);
        float interval = 0f;
        Exception thrown = null;
        try
        {
            duringMove?.Invoke();
            interval = grass.updateInterval;
            if (nativeError != null) throw nativeError;
        }
        catch (Exception error) when (ReferenceEquals(error, nativeError)) { thrown = error; }
        finally
        {
            Equal(nativeError, PatchWorld_GrassSpread.Finalizer(thrown, lease));
        }
        return interval;
    }

    private static World NewWorld() => new() { Pointer = (IntPtr)(++_worldId) };

    private static void SetWorld()
    {
        Managers.Inst = new Managers { world = NewWorld() };
        NetworkBigBoss.HasWorldAuth = true;
        ModConfig.Enabled.Value = true;
        PatchEconomy_MerchantSpeed.Width = 1200f;
        PatchEconomy_MerchantSpeed.Reads = 0;
        Time.unscaledTime = 0f;
    }

    private static void Equal<T>(T expected, T actual, string detail = null)
    {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"expected {expected}, got {actual} {detail}");
    }
}
