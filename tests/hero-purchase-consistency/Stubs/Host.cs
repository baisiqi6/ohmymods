// Host-boundary stand-ins: BepInEx paths/logging, Harmony attributes (compile-only) and the
// ModConfig entries the compiled production files read. No Harmony patch is ever applied here.
using System;
using System.Collections.Generic;

namespace BepInEx
{
    public static class Paths
    {
        public static string ConfigPath = "";
    }
}

namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public sealed class HarmonyPatch : Attribute
    {
        public HarmonyPatch(Type declaringType, string methodName) { }
        public HarmonyPatch(Type declaringType, string methodName, Type[] argumentTypes) { }
    }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class HarmonyPrefix : Attribute { }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class HarmonyPostfix : Attribute { }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class HarmonyFinalizer : Attribute { }

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class HarmonyPriority : Attribute
    {
        public HarmonyPriority(int priority) { }
    }

    public static class Priority
    {
        public const int First = 800;
        public const int Last = 0;
    }
}

namespace KingdomEnhancedMod
{
    // The purchase suite exercises the payable lifecycle with available presentation assets.
    internal enum ShopV2Kind { Hero }

    internal static class ShopV2Art
    {
        internal static bool TryGet(ShopV2Kind kind, int frame, out UnityEngine.Sprite sprite)
        {
            sprite = new UnityEngine.Sprite();
            return true;
        }
    }

    internal sealed class ShopV2Visuals
    {
        internal static ShopV2Visuals Bind(UnityEngine.GameObject root, UnityEngine.SpriteRenderer renderer,
            ShopV2Kind kind) => new ShopV2Visuals();
        internal void TickMerchant(float now) { }
        internal void TickHero(int leftState, int rightState, float now) { }
        internal void Clear() { }
    }

    internal sealed class CustomShopLighting
    {
        internal CustomShopLighting(string owner) { }
        internal string Status => "ready";
        internal bool Attach(UnityEngine.Transform root, int biome) => true;
        internal void Tick(bool allowed) { }
        internal void Dispose() { }
    }

    internal sealed class ConfigEntryBool
    {
        internal bool Value;
    }

    internal static class ModConfig
    {
        internal static ConfigEntryBool Enabled = new ConfigEntryBool { Value = true };
        internal static ConfigEntryBool HeroArcherEnabled = new ConfigEntryBool { Value = true };
    }

    internal sealed class ManualLogSource
    {
        internal readonly List<string> Lines = new List<string>();
        internal void LogInfo(string message) => Lines.Add("INFO " + message);
        internal void LogWarning(string message) => Lines.Add("WARN " + message);
        internal void Clear() => Lines.Clear();
    }

    internal sealed class KingdomEnhancedPlugin
    {
        internal static KingdomEnhancedPlugin Instance = new KingdomEnhancedPlugin();
        internal ManualLogSource LogSource = new ManualLogSource();
    }
}
