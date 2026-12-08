using System;
using System.Collections.Generic;

namespace HarmonyLib
{
    internal sealed class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type type, string name) { }
    }
    internal sealed class HarmonyPrefix : Attribute { }
    internal sealed class HarmonyFinalizer : Attribute { }
}

namespace UnityEngine
{
    internal static class Time
    {
        internal static float unscaledTime { get; set; }
    }
}

internal sealed class World
{
    internal IntPtr Pointer { get; init; }
    internal bool IsWinter { get; set; }
}

internal sealed class Managers
{
    internal static Managers Inst { get; set; }
    internal static bool InstExists => Inst != null;
    internal World world { get; set; }
}

internal static class NetworkBigBoss
{
    internal static bool HasWorldAuth { get; set; }
}

internal sealed class Grass
{
    internal const int STAGE_MAX = 7;
    private static int _nextPointer;
    private float _interval = 15f;

    internal IntPtr Pointer { get; init; } = (IntPtr)(++_nextPointer);
    internal int _stage { get; set; }
    internal Grass _leftPatch { get; set; }
    internal Grass _rightPatch { get; set; }
    internal int Reads { get; private set; }
    internal int Writes { get; private set; }
    internal Action<float> BeforeWrite { get; set; }
    internal Action<float> AfterWrite { get; set; }
    internal Action BeforeRead { get; set; }

    internal float updateInterval
    {
        get
        {
            Reads++;
            BeforeRead?.Invoke();
            return _interval;
        }
        set
        {
            BeforeWrite?.Invoke(value);
            _interval = value;
            Writes++;
            AfterWrite?.Invoke(value);
        }
    }

    internal sealed class _GrassUpdate_d__25
    {
        internal int __1__state { get; init; }
        internal Grass __4__this { get; init; }
        internal bool MoveNext() => true;
    }
}

namespace KingdomEnhancedMod
{
    internal static class ModConfig
    {
        internal static Toggle Enabled { get; } = new();
        internal sealed class Toggle
        {
            internal bool Value { get; set; }
        }
    }

    internal static class PatchEconomy_MerchantSpeed
    {
        internal static float Width { get; set; }
        internal static int Reads { get; set; }

        internal static float ReadIslandWidthMultiplier(float maxMultiplier)
        {
            Reads++;
            return MerchantSpeedPolicy.ComputeWidthMultiplier(Width, 200f, 0, maxMultiplier);
        }
    }

    internal sealed class KingdomEnhancedPlugin
    {
        internal static KingdomEnhancedPlugin Instance { get; } = new();
        internal TestLog LogSource { get; } = new();
    }

    internal sealed class TestLog
    {
        internal List<string> Infos { get; } = new();
        internal List<string> Warnings { get; } = new();
        internal bool ThrowOnWarning { get; set; }
        internal void LogInfo(string message) => Infos.Add(message);
        internal void LogWarning(string message)
        {
            if (ThrowOnWarning) throw new InvalidOperationException("Logger failure");
            Warnings.Add(message);
        }
    }
}
