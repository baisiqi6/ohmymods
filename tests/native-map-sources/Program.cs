using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingdomEnhancedMod;
using UnityEngine;
using UnityEngine.UI;
using UnityObject = UnityEngine.Object;

internal static class Program
{
    private const int Steed = MapCustomIconCatalog.SteedIconType;
    private const string Greece = "data/campaigndata_greece";
    private const string Norse = "data/campaigndata_norselands";
    private const string Deadlands = "data/campaigndata_deadlands";
    private const string Egypt = "data/campaigndata_egyptian";
    private const string Missing = "data/campaigndata_oakandbirch";
    private static readonly int[] Island11 = { 21, 22, 23, 24, 25, 26, 13, 6 };
    private static readonly int[] Island13 = { 14, 15, 16, 2, 7, 4, 3, 38 };
    private static readonly int[] Island14 = { 39, 40, 41, 42, 43, 44, 45 };
    private static int _checks, _failures;

    private static void Check(bool condition, string description)
    {
        _checks++;
        if (condition) return;
        _failures++;
        Console.WriteLine("FAIL: " + description);
    }

    private static bool HasFrames(UIMapIcon icon, int selection)
        => icon != null && icon.gameObject != null && icon.typeSelection == selection &&
            icon.sprites != null && icon.sprites.Length == 2 && icon.sprites[0] != null && icon.sprites[1] != null;

    private static void CheckIsland(int island, int[] selections, string context)
    {
        foreach (int selection in selections)
            Check(HasFrames(MapIconSources.Resolve(null, Steed, selection), selection),
                context + " island " + island + " has both frames for " + selection);
    }

    private static CampaignData MakeCampaign(IEnumerable<int> selections, int inactive = -1)
    {
        var prefab = new GameObject("Land prefab");
        foreach (int selection in selections)
        {
            var icon = MakeIcon(selection);
            icon.transform.SetParent(prefab.transform, false);
            icon.gameObject.SetActive(selection != inactive);
        }
        return new CampaignData { mapLandPrefabs = new Il2CppReferenceArray<GameObject>(prefab) };
    }

    private static UIMapIcon MakeIcon(int selection)
    {
        var go = new GameObject("Steed " + selection);
        var icon = new UIMapIcon(go) { iconType = Steed, typeSelection = selection };
        icon.sprites = new Il2CppReferenceArray<Sprite>(new Sprite(), new Sprite());
        return icon;
    }

    private static void InitialAndIslandSwitch()
    {
        CheckIsland(11, Island11, "initial");
        CheckIsland(13, Island13, "initial");
        Check(MapCustomIconAssets.CachedSourceCount == 3, "all three custom sources cached");
        Check(Resources.Count(Norse) == 1 && Resources.Count(Deadlands) == 1 && Resources.Count(Greece) == 1,
            "campaigns loaded lazily once");

        CampaignData oldNorse = Resources.Loaded[Norse], oldDeadlands = Resources.Loaded[Deadlands];
        UIMapIcon oldNorseIcon = MapIconSources.ResolveNativeOnly(Steed, 21);
        UIMapIcon oldDeadlandsIcon = MapIconSources.ResolveNativeOnly(Steed, 14);
        Resources.UnloadUnusedAssets(Norse, Deadlands);
        Check(oldNorse == null && oldDeadlands == null && oldNorseIcon == null && oldDeadlandsIcon == null &&
            oldNorse is not null && oldDeadlands is not null && oldNorseIcon is not null && oldDeadlandsIcon is not null,
            "unload leaves fake-null managed campaign and icon references");

        CheckIsland(13, Island13, "after switch");
        CheckIsland(11, Island11, "after switching back");
        Check(Resources.Count(Norse) == 2 && Resources.Count(Deadlands) == 2 && Resources.Count(Greece) == 1,
            "only unloaded campaigns reload once");
        CheckIsland(11, Island11, "hot path");
        CheckIsland(13, Island13, "hot path");
        Check(Resources.Count(Norse) == 2 && Resources.Count(Deadlands) == 2 && Resources.Count(Greece) == 1,
            "live lookups issue no further loads");
    }

    private static void PartialAndSpriteUnload()
    {
        CampaignData data = Resources.Loaded[Deadlands];
        UIMapIcon probe = MapIconSources.ResolveNativeOnly(Steed, 16);
        UIMapIcon trap = MapIconSources.ResolveNativeOnly(Steed, 14);
        UIMapIcon other = MapIconSources.ResolveNativeOnly(Steed, 15);
        UnityObject.Destroy(trap.gameObject);
        UnityObject.Destroy(other.gameObject);
        Check(data != null && probe != null && trap == null && other == null,
            "individual icon loss leaves campaign and probe live");

        Resources.Factories[Deadlands] = () => MakeCampaign(new[] { 16, 14, 15, 2, 7 }, inactive: 14);
        UIMapIcon inactive = MapIconSources.ResolveNativeOnly(Steed, 14);
        Check(HasFrames(inactive, 14) && !inactive.gameObject.activeSelf && !ReferenceEquals(inactive, trap),
            "dead trap key reloads its campaign and returns the live inactive replacement");
        UIMapIcon replaced = MapIconSources.ResolveNativeOnly(Steed, 15);
        Check(HasFrames(replaced, 15) && !ReferenceEquals(replaced, other) && Resources.Count(Deadlands) == 3,
            "harvest replaces another dead entry during the same load");

        Resources.Factories[Deadlands] = () => MakeCampaign(new[] { 16, 14, 15, 2, 7 }, inactive: 15);
        UnityObject.Destroy(replaced.sprites[0]);
        UnityObject.Destroy(replaced.sprites[1]);
        Check(replaced.gameObject != null && replaced.sprites[0] == null && replaced.sprites[1] == null,
            "sprite-only unload leaves the cached object live");
        var local = new UILand { _mapIcons = new Il2CppReferenceArray<UIMapIcon>(replaced) };
        UIMapIcon restored = MapIconSources.ResolveNativeOnly(local, Steed, 15);
        Check(HasFrames(restored, 15) && !restored.gameObject.activeSelf && !ReferenceEquals(restored, replaced) &&
            Resources.Count(Deadlands) == 4, "local and indexed sources with all sprites dead are bypassed");
        UIMapIcon goodLocal = MakeIcon(15);
        var host = new UIDynamicMapIcon { _mapIcons = new Il2CppReferenceArray<UIMapIcon>(goodLocal) };
        local._dynamicMapIcons = new Il2CppReferenceArray<UIDynamicMapIcon>(host);
        Check(ReferenceEquals(MapIconSources.ResolveNativeOnly(local, Steed, 15), goodLocal) &&
            Resources.Count(Deadlands) == 4, "live local dynamic catalog keeps priority");

        // Trigger a harvest with a different key while an unusable inactive entry remains indexed.
        UIMapIcon current14 = MapIconSources.ResolveNativeOnly(Steed, 14);
        UnityObject.Destroy(restored.sprites[0]);
        UnityObject.Destroy(restored.sprites[1]);
        UnityObject.Destroy(current14.gameObject);
        UIMapIcon trigger = MapIconSources.ResolveNativeOnly(Steed, 14);
        Check(HasFrames(trigger, 14) && Resources.Count(Deadlands) == 5,
            "current selection 14 loss triggers the harvest reload");
        UIMapIcon replacedInactive = MapIconSources.ResolveNativeOnly(Steed, 15);
        Check(HasFrames(replacedInactive, 15) &&
            !replacedInactive.gameObject.activeSelf && Resources.Count(Deadlands) == 5,
            "harvest overwrites dead inactive-source sprites without a second load");
    }

    private static void CustomSceneUnloadAndDecodeFailure()
    {
        int[] selections = { 3, 4, 38 };
        var previous = new UIMapIcon[selections.Length];
        for (int i = 0; i < selections.Length; i++) previous[i] = MapCustomIconAssets.Resolve(Steed, selections[i]);
        var root = previous[0].transform.parent.gameObject;
        Check(root.name == MapCustomIconAssets.SourceRootName, "custom sources share the named root");
        UnityObject.Destroy(root);
        Check(root == null && MapCustomIconAssets.CachedSourceCount == 0 && previous[0].sprites[0] != null,
            "scene unload destroys sources while their owned assets may survive");
        for (int i = 0; i < selections.Length; i++)
        {
            Sprite oldNormal = previous[i].sprites[0], oldLocked = previous[i].sprites[1];
            Texture2D oldTexture = oldNormal.texture;
            UIMapIcon next = MapCustomIconAssets.Resolve(Steed, selections[i]);
            Check(HasFrames(next, selections[i]) && !ReferenceEquals(previous[i], next) &&
                !ReferenceEquals(root, next.transform.parent.gameObject), "scene unload rebuilds custom " + selections[i]);
            Check(oldNormal == null && oldLocked == null && oldTexture == null,
                "recovery destroys surviving assets for " + selections[i]);
        }
        Check(MapCustomIconAssets.CachedSourceCount == 3, "three live custom sources after recovery");

        UIMapIcon old = MapCustomIconAssets.Resolve(Steed, 3);
        UnityObject.Destroy(old.sprites[1]);
        UIMapIcon rebuilt = MapCustomIconAssets.Resolve(Steed, 3);
        Check(HasFrames(rebuilt, 3) && old == null && old.sprites[0] == null, "custom sprite-only loss rebuilds");
        GameObject survivor = rebuilt.gameObject;
        UnityObject.Destroy(rebuilt);
        Check(survivor != null && HasFrames(MapCustomIconAssets.Resolve(Steed, 3), 3) && survivor == null,
            "custom component loss rebuilds and destroys the surviving source object");

        MapCustomIconAssets.Reset();
        ImageConversion.FailNextLoad = true;
        int decodeCount = ImageConversion.Loads;
        Check(MapCustomIconAssets.Resolve(Steed, 3) == null && ImageConversion.Loads == decodeCount + 1,
            "genuine decoder failure starts with a single attempt");
        Check(MapCustomIconAssets.Resolve(Steed, 3) == null && ImageConversion.Loads == decodeCount + 1 &&
            MapCustomIconAssets.CachedSourceCount == 0, "decoder failure stays latched");
        MapCustomIconAssets.Reset();
        Check(HasFrames(MapCustomIconAssets.Resolve(Steed, 3), 3) && ImageConversion.Loads == decodeCount + 2,
            "reset clears decoder failure");
    }

    private static void MissingCampaignStaysLatched()
    {
        Check(Resources.Count(Missing) == 1, "initial custom misses probed absent campaign once");
        int before = Resources.Count(Norse);
        Resources.UnloadUnusedAssets(Norse);
        for (int i = 0; i < 4; i++)
            Check(MapIconSources.ResolveNativeOnly(Steed, 99) == null, "unknown mount stays absent");
        Check(Resources.Count(Norse) == before + 1, "campaign liveness detects unload on a cache miss");
        Check(Resources.Count(Missing) == 1, "repeated misses do not reload absent campaign");
    }

    private static void EgyptCampaign()
    {
        int missingLoads = Resources.Count(Egypt);
        Check(missingLoads == 1, "old game attempts the missing Egypt campaign once");
        foreach (int selection in Island14)
            Check(MapIconSources.ResolveNativeOnly(Steed, selection) == null, "old game skips Egypt type " + selection);
        Check(Resources.Count(Egypt) == missingLoads, "missing Egypt stays latched across lookups");

        MapIconSources.Reset();
        Resources.Factories[Egypt] = () => MakeCampaign(Island14);
        CheckIsland(14, Island14, "Egypt campaign");
        CheckIsland(14, Island14, "Egypt campaign cached");
        Check(Resources.Count(Egypt) == missingLoads + 1, "all seven Egypt sources come from one lazy load");
        Resources.UnloadUnusedAssets(Egypt);
        CheckIsland(14, Island14, "Egypt campaign after unload");
        Check(Resources.Count(Egypt) == missingLoads + 2, "Egypt campaign reloads once after native unload");
    }

    private static int Main()
    {
        Resources.Factories[Greece] = () => MakeCampaign(new[] { MapCustomIconCatalog.TemplateSelection });
        Resources.Factories[Norse] = () => MakeCampaign(Island11);
        Resources.Factories[Deadlands] = () => MakeCampaign(new[] { 16, 14, 15, 2, 7 });
        Resources.Factories["data/campaigndata_bamboo"] = () => MakeCampaign(Array.Empty<int>());
        InitialAndIslandSwitch();
        PartialAndSpriteUnload();
        CustomSceneUnloadAndDecodeFailure();
        MissingCampaignStaysLatched();
        EgyptCampaign();
        EgyptExtensionCampaigns();
        MapCustomIconAssets.Reset();
        MapIconSources.Reset();
        Console.WriteLine($"checks={_checks} passed={_checks - _failures} failed={_failures}");
        return _failures == 0 ? 0 : 1;
    }

    private static void EgyptExtensionCampaigns()
    {
        MapIconSources.Reset();
        int[] mythic = { 29, 30, 31, 32, 33, 34, 35, 36, 37 };
        int[] classic = { 0, 1, 5 };
        Resources.Factories[Greece] = () => MakeCampaign(new List<int>(mythic) { 0, 1, 5 });
        Resources.Factories[Missing] = () => MakeCampaign(classic);
        foreach (int type in classic)
        {
            UIMapIcon egypt = MapIconSources.ResolveEgyptExtensionSteed(null, type);
            Check(HasFrames(egypt, type), "Egypt classic silhouette frames for " + type);
            Check(!ReferenceEquals(egypt, MapIconSources.ResolveNativeOnly(Steed, type)),
                "Egypt classic source does not replace native Greek source for " + type);
        }
        UIMapIcon lost = MapIconSources.ResolveEgyptExtensionSteed(null, 5);
        UnityObject.Destroy(lost.gameObject);
        UIMapIcon recovered = MapIconSources.ResolveEgyptExtensionSteed(null, 5);
        Check(HasFrames(recovered, 5) && !ReferenceEquals(recovered, MapIconSources.ResolveNativeOnly(Steed, 5)),
            "losing an individual classic source reloads the correct Egyptian icon");
        foreach (var definition in CrossWorldMountCatalog.Definitions)
        {
            if (!CrossWorldMountPolicy.IsDefinitionAvailableInBiome(6, definition)) continue;
            int type = definition.SteedTypeId;
            Check(HasFrames(MapIconSources.ResolveEgyptExtensionSteed(null, type), type), "Egypt map frames for " + definition.Id);
        }
        Check(HasFrames(MapIconSources.ResolveEgyptExtensionSteed(null, 33), 33), "night chariot resolves its native silhouette");
        foreach (var def in MapCustomIconCatalog.Defs)
        {
            UIMapIcon custom = MapIconSources.ResolveEgyptExtensionSteed(null, def.Selection);
            Check(MapIconSources.TryGetOwnedSteedSize(custom, out float width, out float height)
                && width == def.UiWidth && height == def.UiHeight, "Egypt embedded silhouette uses authored size " + def.Selection);
            Check(!MapIconSources.TryGetOwnedSteedSize(MakeIcon(def.Selection), out _, out _),
                "a matching native type is still sized from its sprite " + def.Selection);
        }
    }
}

internal sealed class CampaignData : UnityObject
{
    internal Il2CppReferenceArray<GameObject> mapLandPrefabs;
}

internal sealed class UILand : UnityObject
{
    internal Il2CppReferenceArray<UIMapIcon> _mapIcons;
    internal Il2CppReferenceArray<UIDynamicMapIcon> _dynamicMapIcons;
}

internal sealed class UIDynamicMapIcon : Component
{
    internal Il2CppReferenceArray<UIMapIcon> _mapIcons;
}

internal sealed class UIMapIcon : Component
{
    internal int iconType, typeSelection;
    internal Il2CppReferenceArray<Sprite> sprites;
    internal Image icon = new Image();
    internal Text text = new Text();

    internal UIMapIcon(GameObject owner)
    {
        gameObject = owner;
        owner.Components.Add(this);
    }
}

namespace KingdomEnhancedMod
{
    internal sealed class KingdomEnhancedPlugin
    {
        internal static KingdomEnhancedPlugin Instance { get; }
        internal readonly TestLog LogSource = new TestLog();
    }

    internal sealed class TestLog
    {
        internal void LogInfo(string message) { }
        internal void LogWarning(string message) { }
    }
}

namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    internal sealed class Il2CppReferenceArray<T>
    {
        private readonly T[] _items;
        internal Il2CppReferenceArray(int length) => _items = new T[length];
        internal Il2CppReferenceArray(params T[] items) => _items = items;
        internal int Length => _items.Length;
        internal T this[int i] { get => _items[i]; set => _items[i] = value; }
    }
}

namespace UnityEngine
{
    internal class Object
    {
        internal bool Destroyed { get; private set; }

        internal static bool IsNull(Object value) => value is null || value.Destroyed;
        public static bool operator ==(Object left, Object right)
        {
            if (left is null) return IsNull(right);
            if (right is null) return IsNull(left);
            return ReferenceEquals(left, right);
        }
        public static bool operator !=(Object left, Object right) => !(left == right);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

        internal static void Destroy(Object obj)
        {
            if (obj == null) return;
            obj.Destroyed = true;
            if (obj is GameObject go)
            {
                foreach (Component component in go.Components) Destroy(component);
                foreach (Transform child in go.transform.Children.ToArray()) Destroy(child.gameObject);
                go.transform.SetParent(null, false);
            }
        }

        internal static UIMapIcon Instantiate(UIMapIcon source, Transform parent, bool worldPositionStays)
        {
            var clone = new UIMapIcon(new GameObject(source.gameObject.name))
            {
                iconType = source.iconType,
                typeSelection = source.typeSelection,
                sprites = source.sprites
            };
            clone.transform.SetParent(parent, worldPositionStays);
            return clone;
        }
    }

    internal class Component : Object
    {
        internal GameObject gameObject;
        internal Transform transform => gameObject.transform;
    }

    internal sealed class GameObject : Object
    {
        internal readonly List<Component> Components = new List<Component>();
        internal readonly RectTransform transform;
        internal string name;
        internal bool activeSelf { get; private set; } = true;

        internal GameObject(string name)
        {
            this.name = name;
            transform = new RectTransform { gameObject = this };
            Components.Add(transform);
        }

        internal void SetActive(bool active) => activeSelf = active;
        internal T GetComponent<T>() where T : Component => Components.Find(c => c is T && c != null) as T;

        internal T[] GetComponentsInChildren<T>(bool includeInactive) where T : Component
        {
            if (!includeInactive && !activeSelf) return Array.Empty<T>();
            var found = new List<T>();
            foreach (Component component in Components)
                if (component is T match && match != null) found.Add(match);
            foreach (Transform child in transform.Children)
                found.AddRange(child.gameObject.GetComponentsInChildren<T>(includeInactive));
            return found.ToArray();
        }
    }

    internal class Transform : Component
    {
        internal readonly List<Transform> Children = new List<Transform>();
        internal Transform parent;

        internal void SetParent(Transform next, bool worldPositionStays)
        {
            parent?.Children.Remove(this);
            parent = next;
            parent?.Children.Add(this);
        }
    }

    internal sealed class RectTransform : Transform
    {
        internal Vector2 sizeDelta;
        internal Vector3 localScale;
    }

    internal readonly record struct Vector2(float x, float y);
    internal readonly record struct Vector3(float x, float y, float z)
    {
        internal static Vector3 one => new Vector3(1, 1, 1);
    }
    internal readonly record struct Rect(float x, float y, float width, float height)
    {
        internal float xMin => x;
        internal float yMin => y;
        internal float xMax => x + width;
        internal float yMax => y + height;
    }
    internal readonly record struct Color32(byte r, byte g, byte b, byte a);
    internal enum TextureFormat { RGBA32 }
    internal enum FilterMode { Point }
    internal enum TextureWrapMode { Clamp }
    internal enum SpriteMeshType { FullRect }

    internal sealed class Texture2D : Object
    {
        public void Apply(bool updateMipmaps, bool makeNoLongerReadable) { }
        internal int width, height, anisoLevel;
        internal FilterMode filterMode;
        internal TextureWrapMode wrapMode;
        internal Color32[] Pixels;

        internal Texture2D(int width, int height, TextureFormat format, bool mipmap)
        {
            this.width = width;
            this.height = height;
        }

        internal Color32[] GetPixels32() => Pixels;
    }

    internal static class ImageConversion
    {
        internal static int Loads;
        internal static bool FailNextLoad;

        internal static bool LoadImage(Texture2D texture, byte[] bytes, bool markNonReadable)
        {
            Loads++;
            if (FailNextLoad)
            {
                FailNextLoad = false;
                return false;
            }
            RuntimeProbe.Png.Decode(bytes, out int w, out int h, out Color32[] rows);
            var pixels = new Color32[rows.Length];
            for (int y = 0; y < h; y++) Array.Copy(rows, y * w, pixels, (h - y - 1) * w, w);
            texture.width = w;
            texture.height = h;
            texture.Pixels = pixels;
            return true;
        }
    }

    internal sealed class Sprite : Object
    {
        internal Texture2D texture;
        internal static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot, float ppu, uint extrude,
            SpriteMeshType meshType) => new Sprite { texture = texture };
    }

    internal static class Mathf
    {
        internal static int Clamp(int value, int min, int max) => Math.Clamp(value, min, max);
        internal static int FloorToInt(float value) => (int)MathF.Floor(value);
        internal static int CeilToInt(float value) => (int)MathF.Ceiling(value);
    }

    internal static class Resources
    {
        internal static readonly Dictionary<string, Func<CampaignData>> Factories = new();
        internal static readonly Dictionary<string, CampaignData> Loaded = new();
        private static readonly Dictionary<string, int> Counts = new();

        internal static int Count(string path) => Counts.GetValueOrDefault(path);

        internal static T Load<T>(string path) where T : Object
        {
            Counts[path] = Count(path) + 1;
            if (!Factories.TryGetValue(path, out var create)) return null;
            CampaignData data = create();
            Loaded[path] = data;
            return data as T;
        }

        internal static void UnloadUnusedAssets(params string[] paths)
        {
            foreach (string path in paths)
            {
                CampaignData data = Loaded[path];
                for (int i = 0; i < data.mapLandPrefabs.Length; i++) Destroy(data.mapLandPrefabs[i]);
                Destroy(data);
            }
        }

        private static void Destroy(Object obj) => Object.Destroy(obj);
    }
}

namespace UnityEngine.UI
{
    internal sealed class Image : Object
    {
        internal Sprite sprite;
        internal bool raycastTarget;
    }

    internal sealed class Text : Object
    {
        internal bool raycastTarget;
    }
}
