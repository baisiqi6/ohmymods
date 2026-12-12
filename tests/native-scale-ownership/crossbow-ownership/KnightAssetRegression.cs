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
        foreach (string field in new[]{"_poolBuilt", "_loggedPoolShrunk", "_loggedPoolEmpty", "_loggedResolution"})
            patch.GetField(field, Static).SetValue(null, false);
        patch.GetField("_nextAssetRetryAt", Static).SetValue(null, 0f);
        ((IList)Field(patch, "AvailableStyles")).Clear();
        Resources.Loaded.Clear();
        Resources.Assets.Clear();
        Resources.ExactLoads.Clear();
        Resources.BulkLoads.Clear();
        KingdomEnhancedPlugin.Logger.Warnings.Clear();
        foreach (string prefix in new[]{"Knight", "Soldier"})
        {
            var controllers = (RuntimeAnimatorController[])Field(patch, prefix + "Controllers");
            Array.Clear(controllers);
            foreach (string name in (string[])Field(patch, prefix + "ControllerNames"))
                if (name != "knight_norselands" && name != "knight_egypt" && name != "archer_soldier_male_egypt")
                    Resources.Loaded.Add(new RuntimeAnimatorController { name = name });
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
        True((bool)patch.GetMethod("HasCompleteStylePool", Static).Invoke(null, null) == (expected != null), "style pool completes only with the exact Norse controller");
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
            Resources.Loaded.Add(new RuntimeAnimatorController { name = "knight_egypt" });
            Resources.Loaded.Add(new RuntimeAnimatorController { name = "archer_soldier_male_egypt" });
            ResolveKnightAssets(expected, true);
        });
        runCase("Norse Knight rejects a mismatched direct controller without bulk loads", () =>
        {
            PrepareKnightAssets();
            Resources.Assets[NorseKnightPath] = NorseKnightPrefab("knight");
            ResolveKnightAssets(null, true);
        });
        runCase("2.4.0/2.4.3 biome tables complete at five styles without warning or retry", () =>
        {
            var expected = PrepareKnightAssets();
            ResolveKnightAssets(expected, true);
            var available = (IList)Field(typeof(PatchRoles_KnightStyle), "AvailableStyles");
            True(available.Count == 5 && !PatchRoles_KnightStyle.IsStyleAvailable(5), "only the original five styles are available");
            True(KingdomEnhancedPlugin.Logger.Warnings.Count == 0, "missing Egypt is not a partial resolution");
        });
        runCase("2.4.8 requires both Egypt controllers and retries with an incomplete pair", () =>
        {
            PrepareKnightAssets();
            BiomeHolder.Inst.biomePathStrings = new string[7];
            BiomeHolder.Inst.biomePathStrings[6] = "Biomes/Egypt";
            var knight = new RuntimeAnimatorController { name = "knight_egypt" };
            var soldier = new RuntimeAnimatorController { name = "archer_soldier_male_egypt" };
            Resources.Loaded.Add(soldier);
            Type patch = typeof(PatchRoles_KnightStyle);
            var ensure = patch.GetMethod("EnsureStyleAssets", Static);
            ensure.Invoke(null, null);
            var available = (IList)Field(patch, "AvailableStyles");
            var soldiers = (RuntimeAnimatorController[])Field(patch, "SoldierControllers");
            True(available.Count == 5 && !available.Contains(5), "one controller alone does not make Egypt available");
            True(soldiers.Length == 6 && ReferenceEquals(soldier, soldiers[5]), "exact male soldier name resolves");
            True(!(bool)patch.GetMethod("HasCompleteStylePool", Static).Invoke(null, null), "five styles are incomplete when Egypt is present");
            True(KingdomEnhancedPlugin.Logger.Warnings.Exists(message => message.Contains("5/6")), "partial warning reflects six expected styles");
            var baseKnight = Resources.Loaded.Single(c => c.name == "knight") as RuntimeAnimatorController;
            Resources.Assets["Biomes/Egypt"] = new BiomeData
            {
                swapData = new BiomeSwapData
                {
                    animatorSwapPool = new() { new BiomeSwapData.AnimatorSwapData { original = baseKnight, swap = knight } }
                }
            };
            Time.time += 31;
            ensure.Invoke(null, null);
            var knights = (RuntimeAnimatorController[])Field(patch, "KnightControllers");
            True(available.Count == 6 && PatchRoles_KnightStyle.IsStyleAvailable(5), "six pairs are usable after Egypt resolves");
            True(ReferenceEquals(knight, knights[5]), "Egypt knight resolves from biome swap pool");
            True((bool)patch.GetMethod("HasCompleteStylePool", Static).Invoke(null, null), "six styles complete the pool");
            int loads = Resources.ExactLoads.Count;
            Time.time += 31;
            ensure.Invoke(null, null);
            True(loads == Resources.ExactLoads.Count, "complete 2.4.8 pool stops retrying");
        });
        runCase("an uninitialized biome table does not certify legacy five-style completion", () =>
        {
            PrepareKnightAssets();
            Type patch = typeof(PatchRoles_KnightStyle);
            var ensure = patch.GetMethod("EnsureStyleAssets", Static);
            foreach (BiomeHolder holder in new[] { null, new BiomeHolder(), new BiomeHolder { biomePathStrings = Array.Empty<string>() } })
            {
                BiomeHolder.Inst = holder;
                ensure.Invoke(null, null);
                True(!(bool)patch.GetMethod("HasCompleteStylePool", Static).Invoke(null, null), "no table is not evidence of missing Egypt");
                Time.time += 31;
            }
        });
        runCase("a reused Egypt knight restores its native controller before the next life is styled", () =>
        {
            PrepareKnightAssets();
            BiomeHolder.Inst.BiomeIndex = 6;
            BiomeHolder.Inst.biomePathStrings = new string[7];
            var egypt = new RuntimeAnimatorController { name = "knight_egypt" };
            Resources.Loaded.Add(egypt);
            Resources.Loaded.Add(new RuntimeAnimatorController { name = "archer_soldier_male_egypt" });
            Type patch = typeof(PatchRoles_KnightStyle);
            patch.GetMethod("EnsureStyleAssets", Static).Invoke(null, null);

            var go = new GameObject("Knight") { tag = "Knight" };
            var knight = go.AddComponent<Knight>();
            knight._animator = go.AddComponent<Animator>();
            knight._animator.runtimeAnimatorController = egypt;
            PatchRoles_KnightStyle.ApplyPanelRestyle(knight); // identity stub chooses medieval.
            True(knight._animator.runtimeAnimatorController.name == "knight", "panel overwrites the native Egypt skin");

            PatchRoles_KnightStyle.OnKnightActivated(knight);
            True(ReferenceEquals(egypt, knight._animator.runtimeAnimatorController),
                "pool reuse restores the native Egypt skin before a new identity is applied");
        });
        runCase("a reused Europe knight styled as Egypt restores its native controller before the next life is styled", () =>
        {
            PrepareKnightAssets();
            BiomeHolder.Inst.BiomeIndex = 0;
            BiomeHolder.Inst.biomePathStrings = new string[7];
            var egypt = new RuntimeAnimatorController { name = "knight_egypt" };
            Resources.Loaded.Add(egypt);
            Resources.Loaded.Add(new RuntimeAnimatorController { name = "archer_soldier_male_egypt" });
            Type patch = typeof(PatchRoles_KnightStyle);
            patch.GetMethod("EnsureStyleAssets", Static).Invoke(null, null);
            var nativeMedieval = ((RuntimeAnimatorController[])Field(patch, "KnightControllers"))[0];

            var go = new GameObject("Knight") { tag = "Knight" };
            var knight = go.AddComponent<Knight>();
            knight._animator = go.AddComponent<Animator>();
            knight._animator.runtimeAnimatorController = nativeMedieval;
            int previousStyle = KnightIdentityRuntime.NextStyle;
            try
            {
                KnightIdentityRuntime.NextStyle = PatchRoles_KnightStyle.EgyptStyleIndex;
                PatchRoles_KnightStyle.ApplyPanelRestyle(knight);
                True(ReferenceEquals(egypt, knight._animator.runtimeAnimatorController),
                    "panel overwrites the native Europe skin with Egypt");

                PatchRoles_KnightStyle.OnKnightActivated(knight);
                True(ReferenceEquals(nativeMedieval, knight._animator.runtimeAnimatorController),
                    "pool reuse restores the native Europe skin before a new identity is applied");
            }
            finally
            {
                KnightIdentityRuntime.NextStyle = previousStyle;
            }
        });
        Resources.Loaded.Clear();
        Resources.Assets.Clear();
    }
}
