#if IL2CPP && !ANDROID && BIE && !FRAME_WATCH_HOST && KTC_GAME_250
using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static unsafe class PatchPerf_Physics2DTuner
{
    private const int OptionsSize = 64, ProbeSize = 128;
    private const byte Canary = 0xCC;
    private static readonly bool IsWindows = OperatingSystem.IsWindows();

    [StructLayout(LayoutKind.Sequential, Size = OptionsSize)]
    private struct NativePhysicsJobOptions2D
    {
        internal byte UseMultithreading, UseConsistencySorting;
        private ushort _padding;
        private fixed int _options[15];
    }

    private static delegate* unmanaged[Cdecl]<IntPtr, void> _get, _set;
    private static NativePhysicsJobOptions2D _original;
    private static (int Workers, bool AutoSync, int Velocity, int Position) _stock;
    private static bool _applied, _unavailable;

    // Runs on the Unity main thread. Native calls are limited to state transitions.
    internal static void Sync()
    {
        if (!IsWindows || _unavailable) return;
        bool desired = ModConfig.Enabled?.Value == true && ModConfig.Physics2DMultithreadingEnabled?.Value == true;
        if (desired == _applied) return;

        if (desired)
        {
            Apply();
            return;
        }

        var log = KingdomEnhancedPlugin.Instance?.LogSource;
        if (RestoreStock())
        {
            _applied = false;
            log?.LogInfo("[Physics2D] restored STOCK");
        }
        else
        {
            _unavailable = true;
            log?.LogWarning("[Physics2D] STOCK restore could not be verified");
        }
    }

    private static void CaptureStock()
    {
        _get = (delegate* unmanaged[Cdecl]<IntPtr, void>)
            IL2CPP.il2cpp_resolve_icall("UnityEngine.Physics2D::get_jobOptions_Injected");
        _set = (delegate* unmanaged[Cdecl]<IntPtr, void>)
            IL2CPP.il2cpp_resolve_icall("UnityEngine.Physics2D::set_jobOptions_Injected");
        if (_get == null || _set == null)
            throw new InvalidOperationException("jobOptions ICalls are unavailable");

        Span<byte> probe = stackalloc byte[ProbeSize];
        if (!ReadValidOptions(probe))
            throw new InvalidOperationException("jobOptions layout did not pass the canary check");

        _original = MemoryMarshal.Read<NativePhysicsJobOptions2D>(probe);
        _stock = ReadSettings();
    }

    private static void Apply()
    {
        var log = KingdomEnhancedPlugin.Instance?.LogSource;
        bool attemptedWrite = false;
        try
        {
            if (_get == null) CaptureStock();

            var expected = _original;
            expected.UseMultithreading = 1;
            expected.UseConsistencySorting = 0;
            var settings = (Workers: Math.Min(5, JobsUtility.JobWorkerMaximumCount),
                AutoSync: false, Velocity: 4, Position: 2);

            var requested = expected;
            attemptedWrite = true;
            _set((IntPtr)(&requested));
            JobsUtility.JobWorkerCount = settings.Workers;
            Physics2D.autoSyncTransforms = settings.AutoSync;
            Physics2D.velocityIterations = settings.Velocity;
            Physics2D.positionIterations = settings.Position;

            if (!OptionsMatch(expected) || ReadSettings() != settings)
                throw new InvalidOperationException("P1_FULL readback did not match the requested settings");
            _applied = true;
        }
        catch (Exception ex)
        {
            _unavailable = true;
            bool restored = attemptedWrite && RestoreStock();
            log?.LogWarning($"[Physics2D] optimization disabled: {ex.Message}");
            if (restored) log?.LogInfo("[Physics2D] restored STOCK");
            else if (attemptedWrite) log?.LogWarning("[Physics2D] STOCK rollback could not be verified");
            return;
        }

        log?.LogInfo("[Physics2D] applied P1_FULL");
    }

    private static bool RestoreStock()
    {
        // Attempt every setting even if one of the native setters fails.
        try { Physics2D.positionIterations = _stock.Position; } catch { }
        try { Physics2D.velocityIterations = _stock.Velocity; } catch { }
        try { Physics2D.autoSyncTransforms = _stock.AutoSync; } catch { }
        try { JobsUtility.JobWorkerCount = _stock.Workers; } catch { }
        try
        {
            var original = _original;
            _set((IntPtr)(&original));
        }
        catch { }

        try { return OptionsMatch(_original) && ReadSettings() == _stock; }
        catch { return false; }
    }

    private static (int Workers, bool AutoSync, int Velocity, int Position) ReadSettings() =>
        (JobsUtility.JobWorkerCount, Physics2D.autoSyncTransforms,
            Physics2D.velocityIterations, Physics2D.positionIterations);

    private static bool OptionsMatch(NativePhysicsJobOptions2D expected)
    {
        Span<byte> probe = stackalloc byte[ProbeSize];
        var expectedBytes = new ReadOnlySpan<byte>(&expected, OptionsSize);
        // Ignore the 2-byte C++ ABI padding between the two bools and the 15 ints.
        return ReadValidOptions(probe)
            && probe[0] == expectedBytes[0] && probe[1] == expectedBytes[1]
            && probe[4..OptionsSize].SequenceEqual(expectedBytes[4..]);
    }

    private static bool ReadValidOptions(Span<byte> probe)
    {
        probe.Fill(Canary);
        fixed (byte* p = probe) _get((IntPtr)p);

        // The highest changed byte must be in the expected 64-byte payload.
        int bytesWritten = probe.Length;
        while (bytesWritten > 0 && probe[bytesWritten - 1] == Canary) bytesWritten--;
        return ValidOptions(probe, bytesWritten);
    }

    private static bool ValidOptions(ReadOnlySpan<byte> probe, int bytesWritten)
    {
        if (bytesWritten != OptionsSize || probe[0] > 1 || probe[1] > 1) return false;
        var values = MemoryMarshal.Cast<byte, int>(probe[4..OptionsSize]);
        for (int i = 0; i < values.Length; i++)
            if ((uint)values[i] > 100000 || (i < 10 && values[i] == 0)) return false;
        return true;
    }
}
#elif MONO && !ANDROID && BIE && !FRAME_WATCH_HOST && KTC_GAME_250
using System;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class PatchPerf_Physics2DTuner
{
    private static PhysicsJobOptions2D _original;
    private static (int Workers, bool AutoSync, int Velocity, int Position) _stock;
    private static bool _captured, _applied, _unavailable;

    internal static void Sync()
    {
        if (_unavailable) return;
        bool desired = ModConfig.Enabled?.Value == true && ModConfig.Physics2DMultithreadingEnabled?.Value == true;
        if (desired == _applied) return;

        if (desired)
        {
            Apply();
            return;
        }

        var log = KingdomEnhancedPlugin.Instance?.LogSource;
        if (RestoreStock())
        {
            _applied = false;
            log?.LogInfo("[Physics2D] restored STOCK");
        }
        else
        {
            _unavailable = true;
            log?.LogWarning("[Physics2D] STOCK restore could not be verified");
        }
    }

    private static void Apply()
    {
        var log = KingdomEnhancedPlugin.Instance?.LogSource;
        bool attemptedWrite = false;
        try
        {
            if (!_captured)
            {
                _original = Physics2D.jobOptions;
                _stock = ReadSettings();
                _captured = true;
            }

            var options = _original;
            options.useMultithreading = true;
            options.useConsistencySorting = false;
            int maximum = JobsUtility.JobWorkerMaximumCount;
            int workers = maximum > 0 ? Math.Min(6, maximum) : JobsUtility.JobWorkerCount;

            attemptedWrite = true;
            Physics2D.jobOptions = options;
            if (maximum > 0) JobsUtility.JobWorkerCount = workers;
            Physics2D.autoSyncTransforms = false;
            Physics2D.velocityIterations = 4;
            Physics2D.positionIterations = 2;

            if (!Physics2D.jobOptions.Equals(options) || ReadSettings() != (workers, false, 4, 2))
                throw new InvalidOperationException("P1_FULL readback did not match the requested settings");
            _applied = true;
        }
        catch (Exception ex)
        {
            _unavailable = true;
            bool restored = attemptedWrite && RestoreStock();
            log?.LogWarning($"[Physics2D] optimization disabled: {ex.Message}");
            if (restored) log?.LogInfo("[Physics2D] restored STOCK");
            else if (attemptedWrite) log?.LogWarning("[Physics2D] STOCK rollback could not be verified");
            return;
        }

        log?.LogInfo("[Physics2D] applied P1_FULL");
    }

    private static bool RestoreStock()
    {
        // Restore all settings even if one Unity setter fails.
        try { Physics2D.positionIterations = _stock.Position; } catch { }
        try { Physics2D.velocityIterations = _stock.Velocity; } catch { }
        try { Physics2D.autoSyncTransforms = _stock.AutoSync; } catch { }
        try
        {
            if (JobsUtility.JobWorkerCount != _stock.Workers) JobsUtility.JobWorkerCount = _stock.Workers;
        }
        catch { }
        try { Physics2D.jobOptions = _original; } catch { }

        try { return Physics2D.jobOptions.Equals(_original) && ReadSettings() == _stock; }
        catch { return false; }
    }

    private static (int Workers, bool AutoSync, int Velocity, int Position) ReadSettings() =>
        (JobsUtility.JobWorkerCount, Physics2D.autoSyncTransforms,
            Physics2D.velocityIterations, Physics2D.positionIterations);
}
#endif
