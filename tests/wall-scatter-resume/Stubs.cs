using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingdomEnhancedMod;
using UnityEngine;

namespace HarmonyLib
{
    internal sealed class HarmonyPatch : Attribute
    {
        internal HarmonyPatch(Type type, string method) { }
    }

    internal sealed class HarmonyPrefix : Attribute { }
    internal sealed class HarmonyPostfix : Attribute { }
}

namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    internal sealed class Il2CppReferenceArray<T>
    {
        private readonly T[] _items;
        internal Il2CppReferenceArray(params T[] items) => _items = items;
        internal int Length => _items.Length;
        internal T this[int index] => _items[index];
    }
}

namespace UnityEngine
{
    internal readonly struct Rect
    {
        internal readonly float xMin, xMax;
        internal Rect(float min, float max) => (xMin, xMax) = (min, max);
    }

    internal struct Vector3 { internal float x; }

    internal sealed class Transform
    {
        internal Transform Parent;
        internal Vector3 position;

        internal bool IsChildOf(Transform other)
        {
            for (Transform current = this; current != null; current = current.Parent)
                if (current == other) return true;
            return false;
        }
    }

    internal sealed class GameObject
    {
        internal static readonly List<GameObject> SceneObjects = new();
        internal static int Scans;
        internal static bool FailScan;
        private static int _nextPointer;
        internal IntPtr Pointer = new(++_nextPointer);
        internal Transform transform = new();
        internal readonly string Tag;

        internal GameObject(string tag) => Tag = tag;
        internal bool CompareTag(string tag) => Tag == tag;

        internal static GameObject[] FindGameObjectsWithTag(string tag)
        {
            Scans++;
            if (FailScan) throw new InvalidOperationException("tag scan failed");
            return SceneObjects.FindAll(go => go == null || go.CompareTag(tag)).ToArray();
        }
    }
}

internal sealed class ScatteredObject
{
    internal GameObject gameObject;
    internal float Spacing = 10f;
    internal float MinSpacing = 6f;
    internal float DistFromRegionEdge;
}

internal sealed class Level
{
    internal readonly Transform transform = new();
    internal Func<Il2CppReferenceArray<ScatteredObject>, Rect, float, float, bool, int> Native;

    // Mimics Harmony dispatch on both the outer call and each nested native invocation.
    internal int PopulateRegionWithScatteredObjects(Il2CppReferenceArray<ScatteredObject> prefabs,
        Rect region, float startPoint, float end, bool deepLog)
    {
        PatchWorld_WallScatterResume.Prefix(this, prefabs, region, startPoint, end, out var state);
        int result = Native(prefabs, region, startPoint, end, deepLog);
        PatchWorld_WallScatterResume.Postfix(this, prefabs, region, startPoint, end, deepLog, ref result, state);
        return result;
    }
}

namespace KingdomEnhancedMod
{
    internal static class ModConfig
    {
        internal static readonly Setting Enabled = new();
        internal sealed class Setting { internal bool Value = true; }
    }

    internal static class MapWidthScope
    {
        // The real generation scope is compiled by the map-width suite.
        internal static bool IsExpandedGenerationActive = true;
    }

    internal sealed class KingdomEnhancedPlugin
    {
        internal static KingdomEnhancedPlugin Instance = new();
        internal readonly LogSink LogSource = new();
    }

    internal sealed class LogSink
    {
        internal readonly List<string> Info = new();
        internal readonly List<string> Warnings = new();
        internal void LogInfo(string message) => Info.Add(message);
        internal void LogWarning(string message) => Warnings.Add(message);
    }
}
