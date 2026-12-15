using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod
{
    /// <summary>
    /// 原生地图图标来源索引（CONTRACT.md：UIDynamicMapIcon._mapIcons 是序列化字段，
    /// 可直接从 CampaignData.mapLandPrefabs 的 prefab 读取，不需要实例化整座地图）。
    ///
    /// - 按战役懒加载，原生缓存失效时重查（路径见 evidence/campaign-resource-paths.json）；
    /// - 只读 prefab 引用：GetComponentsInChildren&lt;UIMapIcon&gt;(true) + 各 UIDynamicMapIcon
    ///   的 _mapIcons catalog；仅实际显示的图标才会被 clone；
    /// - (iconType, typeSelection) 双键匹配（同型变体多世界并存，不能只按 typeSelection）；
    /// - 找不到就是原生缺口：返回 null，由调用方记录精确缺口，绝不替换成别的变体。
    /// </summary>
    internal static class MapIconSources
    {
#if KTC_GAME_248 || KTC_GAME_250
        private const string ClassicCampaignPath = "data/campaigndata_oakandbirch";
        private static readonly Dictionary<int, UIMapIcon> ClassicSteeds = new Dictionary<int, UIMapIcon>(3);
#endif
        private static readonly string[] CampaignPaths =
        {
            "data/campaigndata_greece",
            "data/campaigndata_norselands",
            "data/campaigndata_deadlands",
            "data/campaigndata_bamboo",
            "data/campaigndata_oakandbirch",
            "data/campaigndata_egyptian",
        };

        private static readonly bool[] Searched = new bool[CampaignPaths.Length];
        private static readonly CampaignData[] LoadedCampaigns = new CampaignData[CampaignPaths.Length];
        private static readonly UIMapIcon[] CampaignProbes = new UIMapIcon[CampaignPaths.Length];
        private static readonly bool[] CampaignEverLoaded = new bool[CampaignPaths.Length];
        private static readonly bool[] CampaignHadIcons = new bool[CampaignPaths.Length];
        private static readonly Dictionary<long, UIMapIcon> Index = new Dictionary<long, UIMapIcon>(64);
        private static readonly Dictionary<long, int> KeyCampaign = new Dictionary<long, int>(64);

        private static long Key(int iconType, int selection) => ((long)iconType << 32) ^ (uint)selection;

        /// <summary>
        /// 取图标 prefab 组件（缺失返回 null）。landScoped = 当前岛（其自身 catalog 优先）。
        /// r6：**原生优先**；只有原生确证缺失且属于用户批准的自有范围（steed 1 + type 3/4/38）时，
        /// 才退到自有 source；其余缺源仍是原生缺口（由调用方记录），绝不替换成别的变体。
        /// </summary>
        internal static UIMapIcon Resolve(UILand landScoped, int iconType, int selection)
        {
            UIMapIcon native = ResolveNativeOnly(landScoped, iconType, selection);
            if (native != null) return native;
            if (MapCustomIconCatalog.IsCustomSteed(iconType, selection))
            {
                return MapCustomIconAssets.Resolve(iconType, selection);
            }
            return null;
        }

#if KTC_GAME_248 || KTC_GAME_250
        internal static UIMapIcon ResolveEgyptExtensionSteed(UILand land, int selection)
        {
            const int steedIcon = 1;
            if (selection is 0 or 1 or 5)
            {
                // Greece reuses these type IDs for its own graphics. OakAndBirch is the classic campaign asset.
                int classic = Array.IndexOf(CampaignPaths, ClassicCampaignPath);
                if (ClassicSteeds.TryGetValue(selection, out var previous) && !IsUsable(previous))
                    Searched[classic] = false;
                for (int c = 0; c <= classic; c++)
                {
                    if (NeedsCampaignReload(c)) Searched[c] = false;
                    EnsureSearched(c);
                }
                if (ClassicSteeds.TryGetValue(selection, out var icon) && IsUsable(icon)) return icon;
            }
            return Resolve(land, steedIcon, selection);
        }

        internal static bool TryGetOwnedSteedSize(UIMapIcon icon, out float width, out float height)
        {
            width = height = 0f;
            if (icon == null || icon.gameObject == null
                || !icon.gameObject.name.StartsWith(MapCustomIconAssets.SourceRootName + "_", StringComparison.Ordinal)
                || !MapCustomIconCatalog.TryGet((int)icon.iconType, icon.typeSelection, out var def)) return false;
            width = def.UiWidth;
            height = def.UiHeight;
            return true;
        }
#endif

        /// <summary>只查原生源（无自有 fallback；自有源的模板查找走这里，避免递归）。</summary>
        internal static UIMapIcon ResolveNativeOnly(UILand landScoped, int iconType, int selection)
        {
            try
            {
                UIMapIcon local = FindLocal(landScoped, iconType, selection);
                if (IsUsable(local)) return local;

                long key = Key(iconType, selection);
                if (Index.TryGetValue(key, out UIMapIcon cached))
                {
                    if (IsUsable(cached)) return cached;
                    RemoveStaleKey(key);
                }

                for (int c = 0; c < CampaignPaths.Length; c++)
                {
                    if (Searched[c] && NeedsCampaignReload(c))
                    {
                        Searched[c] = false;
                        PruneStaleKeys();
                    }
                    if (!Searched[c]) EnsureSearched(c);
                    if (Index.TryGetValue(key, out UIMapIcon found) && IsUsable(found)) return found;
                }
            }
            catch (Exception e)
            {
                Log.Once("resolve-" + e.GetType().Name, "resolve icon failed type=" + iconType + " sel=" + selection + ": " + e.Message);
            }
            return null;
        }

        /// <summary>原生索引即用即取（模板查找）。</summary>
        internal static UIMapIcon ResolveNativeOnly(int iconType, int selection)
            => ResolveNativeOnly(null, iconType, selection);

        internal static UIMapIcon ResolveNativeByTypeOnly(int iconType)
        {
            try
            {
                for (int c = 0; c < CampaignPaths.Length; c++)
                {
                    if (Searched[c] && NeedsCampaignReload(c))
                    {
                        Searched[c] = false;
                        PruneStaleKeys();
                    }
                    if (!Searched[c]) EnsureSearched(c);
                }
                UIMapIcon best = null;
                int bestRank = int.MaxValue;
                bool bestActive = false;
                foreach (var entry in Index)
                {
                    if ((int)(entry.Key >> 32) != iconType || !IsUsable(entry.Value)) continue;
                    bool active = SafeActive(entry.Value);
                    int campaign = KeyCampaign.TryGetValue(entry.Key, out int owner) ? owner : int.MaxValue;
                    if (best == null || (active && !bestActive) || (active == bestActive && campaign < bestRank))
                    {
                        best = entry.Value;
                        bestRank = campaign;
                        bestActive = active;
                    }
                }
                return best;
            }
            catch (Exception) { return null; }
        }

        internal static void Reset()
        {
            Array.Clear(Searched, 0, Searched.Length);
            Array.Clear(LoadedCampaigns, 0, LoadedCampaigns.Length);
            Array.Clear(CampaignProbes, 0, CampaignProbes.Length);
            Array.Clear(CampaignEverLoaded, 0, CampaignEverLoaded.Length);
            Array.Clear(CampaignHadIcons, 0, CampaignHadIcons.Length);
            Index.Clear();
            KeyCampaign.Clear();
            Log.OnceKeys.Clear();
#if KTC_GAME_248 || KTC_GAME_250
            ClassicSteeds.Clear();
#endif
        }

        // ------------------------------------------------------------------

        private static UIMapIcon FindLocal(UILand land, int iconType, int selection)
        {
            if (land == null) return null;
            try
            {
                Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UIMapIcon> icons = land._mapIcons;
                if (icons != null)
                {
                    for (int i = 0; i < icons.Length; i++)
                    {
                        UIMapIcon icon = icons[i];
                        if (Matches(icon, iconType, selection)) return icon;
                    }
                }

                Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UIDynamicMapIcon> hosts =
                    land._dynamicMapIcons;
                if (hosts != null)
                {
                    for (int i = 0; i < hosts.Length; i++)
                    {
                        UIDynamicMapIcon host = hosts[i];
                        if (host == null) continue;
                        Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UIMapIcon> catalog = host._mapIcons;
                        if (catalog == null) continue;
                        for (int j = 0; j < catalog.Length; j++)
                        {
                            UIMapIcon icon = catalog[j];
                            if (Matches(icon, iconType, selection)) return icon;
                        }
                    }
                }
            }
            catch (Exception) { }
            return null;
        }

        private static bool Matches(UIMapIcon icon, int iconType, int selection)
        {
            if (!IsUsable(icon)) return false;
            try
            {
                return (int)icon.iconType == iconType && icon.typeSelection == selection;
            }
            catch (Exception) { return false; }
        }

        private static bool IsUsable(UIMapIcon icon)
        {
            try
            {
                if (icon == null || icon.gameObject == null) return false;
                var sprites = icon.sprites;
                if (sprites == null || sprites.Length == 0) return true;
                for (int i = 0; i < sprites.Length; i++)
                    if (sprites[i] != null) return true;
                return false;
            }
            catch (Exception) { return false; }
        }

        private static bool NeedsCampaignReload(int campaign)
            => CampaignEverLoaded[campaign] && (LoadedCampaigns[campaign] == null ||
                (CampaignHadIcons[campaign] && !IsUsable(CampaignProbes[campaign])));

        private static void RemoveStaleKey(long key)
        {
            Index.Remove(key);
            if (KeyCampaign.TryGetValue(key, out int owner)) Searched[owner] = false;
            KeyCampaign.Remove(key);
        }

        private static void PruneStaleKeys()
        {
            var stale = new List<long>();
            foreach (var entry in Index)
                if (!IsUsable(entry.Value)) stale.Add(entry.Key);
            foreach (long key in stale) RemoveStaleKey(key);
        }

        private static void EnsureSearched(int campaign)
        {
            if (Searched[campaign]) return;
            Searched[campaign] = true;
            LoadedCampaigns[campaign] = null;
            CampaignProbes[campaign] = null;
            CampaignHadIcons[campaign] = false;
#if KTC_GAME_248 || KTC_GAME_250
            if (CampaignPaths[campaign] == ClassicCampaignPath) ClassicSteeds.Clear();
#endif
            try
            {
                CampaignData data = Resources.Load<CampaignData>(CampaignPaths[campaign]);
                if (data == null)
                {
                    Log.Once("campaign-missing-" + CampaignPaths[campaign],
                        "campaign asset not found: " + CampaignPaths[campaign] + " (icons from this world unavailable)");
                    return;
                }

                LoadedCampaigns[campaign] = data;
                CampaignEverLoaded[campaign] = true;
                Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<GameObject> prefabs = data.mapLandPrefabs;
                if (prefabs == null) return;
                for (int i = 0; i < prefabs.Length; i++)
                {
                    GameObject prefab = prefabs[i];
                    if (prefab == null) continue;
                    try
                    {
                        Harvest(prefab, campaign);
                    }
                    catch (Exception e)
                    {
                        Log.Once("scan-" + campaign + "-" + i, "scan prefab failed " + prefab.name + ": " + e.Message);
                    }
                }
            }
            catch (Exception e)
            {
                Log.Once("campaign-" + campaign + "-" + e.GetType().Name,
                    "campaign scan failed " + CampaignPaths[campaign] + ": " + e.Message);
            }
        }

        private static void Harvest(GameObject prefab, int campaign)
        {
            UIMapIcon[] icons = prefab.GetComponentsInChildren<UIMapIcon>(true);
            if (icons != null)
            {
                for (int i = 0; i < icons.Length; i++) Add(icons[i], campaign);
            }

            UIDynamicMapIcon[] hosts = prefab.GetComponentsInChildren<UIDynamicMapIcon>(true);
            if (hosts != null)
            {
                for (int i = 0; i < hosts.Length; i++)
                {
                    UIDynamicMapIcon host = hosts[i];
                    if (host == null) continue;
                    Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<UIMapIcon> catalog = host._mapIcons;
                    if (catalog == null) continue;
                    for (int j = 0; j < catalog.Length; j++) Add(catalog[j], campaign);
                }
            }
        }

        private static void Add(UIMapIcon icon, int campaign)
        {
            if (!IsUsable(icon)) return;
            if (!CampaignHadIcons[campaign])
            {
                CampaignProbes[campaign] = icon;
                CampaignHadIcons[campaign] = true;
            }
            int type, selection;
            try
            {
                type = (int)icon.iconType;
                selection = icon.typeSelection;
            }
            catch (Exception) { return; }
#if KTC_GAME_248 || KTC_GAME_250
            if (CampaignPaths[campaign] == ClassicCampaignPath && type == 1 && selection is 0 or 1 or 5)
                ClassicSteeds.TryAdd(selection, icon);
#endif

            long key = Key(type, selection);
            // 优先 active 模板；inactive 变体仅作后备（clone 后由调用方显式激活）。
            if (Index.TryGetValue(key, out UIMapIcon existing) && IsUsable(existing) &&
                (SafeActive(existing) || !SafeActive(icon))) return;
            Index[key] = icon;
            KeyCampaign[key] = campaign;
        }

        private static bool SafeActive(UIMapIcon icon)
        {
            try { return icon.gameObject != null && icon.gameObject.activeSelf; }
            catch (Exception) { return false; }
        }

        internal static class Log
        {
            internal static readonly HashSet<string> OnceKeys = new HashSet<string>(StringComparer.Ordinal);

            internal static void Once(string key, string message)
            {
                try
                {
                    if (!OnceKeys.Add(key)) return;
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[MapIcons] " + message);
                }
                catch (Exception) { }
            }

            internal static void Info(string message)
            {
                try { KingdomEnhancedPlugin.Instance?.LogSource.LogInfo("[MapIcons] " + message); }
                catch (Exception) { }
            }

            internal static void Warn(string message)
            {
                try { KingdomEnhancedPlugin.Instance?.LogSource.LogWarning("[MapIcons] " + message); }
                catch (Exception) { }
            }
        }
    }
}
