using System.Collections;
using System.Reflection;
using KingdomEnhancedMod;
using UnityEngine;

// Shared by both suites. This assembly compiles the real KnightStyle patch,
// while the panel suite keeps its UI-specific style double isolated.
public static class KnightAssetRegression
{
    const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
    static object Field(Type type, string name) => type.GetField(name, Static).GetValue(null);
    static void True(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
    const string NorseKnightPath = "Prefabs/Characters/Norselands/Knight_norselands";
    static RuntimeAnimatorController PrepareKnightAssets(params BiomeSwapData.PrefabSwapData[] swaps)
    {
        Type patch = typeof(PatchRoles_KnightStyle);
        foreach (string field in new[]{"_poolBuilt", "_assetsComplete"})
            patch.GetField(field, Static).SetValue(null, false);
        patch.GetField("_nextAssetRetryAt", Static).SetValue(null, 0f);
        ((IList)Field(patch, "AvailableStyles")).Clear();
        Resources.Loaded.Clear();
        Resources.Assets.Clear();
        Resources.ExactLoads.Clear();
        Resources.BulkLoads.Clear();
        foreach (string prefix in new[]{"Knight", "Soldier"})
        {
            var controllers = (RuntimeAnimatorController[])Field(patch, prefix + "Controllers");
            Array.Clear(controllers);
            foreach (string name in (string[])Field(patch, prefix + "ControllerNames"))
                if (name != "knight_norselands") Resources.Loaded.Add(new RuntimeAnimatorController { name = name });
        }
        BiomeHolder.Inst = new BiomeHolder { biomePathStrings = new string[6] };
        BiomeHolder.Inst.biomePathStrings[BiomeHolder.NorselandsBiomeIndex] = "Biomes/Norselands";
        Resources.Assets["Biomes/Norselands"] = new BiomeData
            { swapData = new BiomeSwapData { prefabSwapPool = new(swaps) } };
        var direct = NorseKnightPrefab();
        Resources.Assets[NorseKnightPath] = direct;
        Managers.Inst.holder = null;
        return direct.GetComponent<Animator>().runtimeAnimatorController;
    }
    static GameObject NorseKnightPrefab(string controller = "knight_norselands")
    {
        var prefab = new GameObject("Knight_norselands");
        prefab.AddComponent<Animator>().runtimeAnimatorController = new() { name = controller };
        return prefab;
    }
    static void ResolveKnightAssets(RuntimeAnimatorController expected, bool directUsed)
    {
        Type patch = typeof(PatchRoles_KnightStyle);
        patch.GetMethod("EnsureStyleAssets", Static).Invoke(null, null);
        var controllers = (RuntimeAnimatorController[])Field(patch, "KnightControllers");
        True(ReferenceEquals(expected, controllers[PatchRoles_KnightStyle.NorseStyleIndex]), "Norse slot uses expected root Animator controller");
        True((bool)Field(patch, "_assetsComplete") == (expected != null), "style pool completes only with the exact Norse controller");
        True(Resources.ExactLoads.Contains(NorseKnightPath) == directUsed, "direct prefab is only loaded after swap misses");
        True(Resources.BulkLoads.Count == 0, "style resolution never calls LoadAll");
        if (expected != null)
        {
            int loads = Resources.ExactLoads.Count;
            Time.time += 31;
            patch.GetMethod("EnsureStyleAssets", Static).Invoke(null, null);
            True(loads == Resources.ExactLoads.Count, "resolved style pool stops retrying");
        }
    }
    public static void Run(Action<string, Action> runCase)
    {
        runCase("Norse Knight prefers exact prefab swap on desktop", () =>
        {
            var exactBase = new GameObject("Knight").AddComponent<Character>();
            var exactNorse = NorseKnightPrefab();
            PrepareKnightAssets(new BiomeSwapData.PrefabSwapData { original = new GameObject("Knight"), swap = NorseKnightPrefab() },
                new BiomeSwapData.PrefabSwapData { original = exactBase.gameObject, swap = exactNorse });
            Managers.Inst.holder = new Holder();
            Managers.Inst.holder.tagCharacterPairs.Add("Knight", exactBase);
            ResolveKnightAssets(exactNorse.GetComponent<Animator>().runtimeAnimatorController, false);
        });
        runCase("Norse Knight uses exact original name when the Holder has no base", () =>
        {
            var valid = NorseKnightPrefab();
            PrepareKnightAssets(new BiomeSwapData.PrefabSwapData { original = new GameObject("Knight"), swap = NorseKnightPrefab("knight") },
                new BiomeSwapData.PrefabSwapData { original = new GameObject("Knight"), swap = valid });
            ResolveKnightAssets(valid.GetComponent<Animator>().runtimeAnimatorController, false);
        });
        runCase("Norse Knight uses the exact prefab path when swap data is unavailable", () =>
        {
            var expected = PrepareKnightAssets();
            BiomeHolder.Inst = null;
            ResolveKnightAssets(expected, true);
        });
        runCase("Norse Knight rejects a mismatched direct controller without bulk loads", () =>
        {
            PrepareKnightAssets();
            Resources.Assets[NorseKnightPath] = NorseKnightPrefab("knight");
            ResolveKnightAssets(null, true);
        });
        Resources.Loaded.Clear();
        Resources.Assets.Clear();
    }
}
