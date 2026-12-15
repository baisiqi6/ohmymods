using System;
using System.Collections.Generic;
#if MONO || IL2CPP
using HarmonyLib;
using UnityEngine;
#endif

namespace KingdomEnhancedMod;

internal static class GhostHintSubdirPolicy
{
    private static string AssetName(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        int separator = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
        string name = (separator < 0 ? path : path.Substring(separator + 1)).Trim();
        return name.Length == 0 ? null : name;
    }

    internal static bool NameMatches(string previousName, string path)
    {
        string name = AssetName(path);
        return name != null && string.Equals(previousName, name, StringComparison.OrdinalIgnoreCase);
    }

    internal static T Find<T>(IEnumerable<T> assets, string path, Func<T, string> getName) where T : class
    {
        string name = AssetName(path);
        if (name == null) return null;

        // Keep the first match at each priority, even when the catalog contains duplicate names.
        T fallback = null;
        foreach (var asset in assets)
        {
            if (asset == null) continue;
            string candidate = getName(asset);
            if (string.Equals(candidate, name, StringComparison.Ordinal)) return asset;
            if (fallback == null && string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
                fallback = asset;
        }
        return fallback;
    }
}

#if MONO || IL2CPP
[HarmonyPatch(typeof(GhostHintTrigger), nameof(GhostHintTrigger.ApplyData))]
internal static class GhostHintTrigger_ApplyData_SubdirRestore_Patch
{
    private static List<GhostHintData> _cache;
    private static readonly HashSet<string> LoggedPaths = new(StringComparer.Ordinal);

    private static void Prefix(GhostHintTrigger __instance, out GhostHintData __state)
    {
        __state = __instance != null ? __instance.hintData : null;
    }

#if MONO
    private static void Postfix(GhostHintTrigger __instance, object data, GhostHintData __state)
#else
    private static void Postfix(GhostHintTrigger __instance, Il2CppSystem.Object data, GhostHintData __state)
#endif
    {
        if (__instance == null || __instance.hintData != null) return;
#if MONO
        string hintDataPath = (data as GhostHintTriggerData)?.hintDataPath;
#else
        string hintDataPath = data?.TryCast<GhostHintTriggerData>()?.hintDataPath;
#endif
        if (__state != null && GhostHintSubdirPolicy.NameMatches(__state.name, hintDataPath))
        {
            __instance.hintData = __state;
            LogOnce(hintDataPath, __state);
            return;
        }

        GhostHintData restored = null;
        if (!string.IsNullOrWhiteSpace(hintDataPath))
        {
            // Unity can unload the native asset even while its managed wrapper remains cached.
            if (_cache == null || _cache.Exists(asset => asset == null))
            {
                _cache = new List<GhostHintData>();
                foreach (var asset in Resources.LoadAll<GhostHintData>("Ghost"))
                    if (asset != null) _cache.Add(asset);
            }
            restored = GhostHintSubdirPolicy.Find(_cache, hintDataPath, asset => asset.name);
        }

        if (restored == null) restored = __state;
        if (restored == null) return;
        __instance.hintData = restored;
        LogOnce(hintDataPath, restored);
    }

    private static void LogOnce(string path, GhostHintData restored)
    {
        if (LoggedPaths.Add(path ?? string.Empty))
            KingdomEnhancedPlugin.Instance?.LogSource.LogInfo($"[GhostHintSubdir] Restored '{path}' as '{restored.name}'");
    }
}
#endif
