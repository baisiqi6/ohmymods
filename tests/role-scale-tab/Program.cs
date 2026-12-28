using System.Text.RegularExpressions;
using KingdomEnhancedMod;
using UnityEngine;

int passed = 0;
void Check(string name, Action test)
{
    test();
    passed++;
    Console.WriteLine("PASS " + name);
}
static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"Expected {expected}, got {actual}");
}
static Mover Actor() => new GameObject("actor").AddComponent<Mover>();
static void World(int index)
{
    BiomeHolder.Inst = new BiomeHolder { BiomeIndex = index };
    Time.frameCount++;
    GreekScaleScope.Tick();
}
static void Custom(Mover mover, float y) =>
    GreekScaleScope.ApplyCustomRoleY(mover.transform, mover, y);

static string ReadSource(string relativePath)
{
    if (File.Exists(relativePath)) return File.ReadAllText(relativePath);
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory != null && !File.Exists(Path.Combine(directory.FullName, relativePath)))
        directory = directory.Parent;
    if (directory == null) throw new FileNotFoundException(relativePath);
    return File.ReadAllText(Path.Combine(directory.FullName, relativePath));
}

Check("role-scale Harmony patches target only native game types", () =>
{
    var nativeTargets = new HashSet<string>(StringComparer.Ordinal)
    {
        "Worker", "Peasant", "WarriorPeasant", "Farmer", "Archer", "Pikeman", "Ninja", "Berserker",
        "Knight", "WarriorGhostLeader", "WarriorGhost", "Banker", "Hermit", "Dog", "Cat", "Deer",
        "ShadufWorker", "JavelinThrower", "Managers",
    };
    string source = ReadSource("il2cpp/RoleScaleRuntime.cs");
    var patches = Regex.Matches(source, @"\bHarmonyPatch(?:Attribute)?\s*\(\s*typeof\s*\(\s*([^)]*)\)");
    Equal(true, nativeTargets.SetEquals(patches.Select(patch => patch.Groups[1].Value.Trim())));
    Equal(patches.Count, Regex.Matches(source, @"\bHarmonyPatch(?:Attribute)?\s*\(").Count);
});

Check("portrait alpha bounds use bottom-up rows and a strict threshold", () =>
{
    byte[] alpha = new byte[24];
    alpha[0] = 10;
    alpha[1 * 6 + 2] = 11;
    alpha[2 * 6 + 4] = 255;
    Equal((2, 1, 3, 2), RolePortraitLayout.FindAlphaBounds(alpha, 6, 4));
    Equal((4, 2, 1, 1), RolePortraitLayout.FindAlphaBounds(alpha, 6, 4, 11));
    Equal((0, 0, 0, 0), RolePortraitLayout.FindAlphaBounds(alpha, 6, 4, 255));
    Equal((0, 0, 0, 0), RolePortraitLayout.FindAlphaBounds(alpha, 6, 5));
});
Check("portrait fit preserves aspect ratio and keeps wide portraits grounded", () =>
{
    Equal((22f, 28f, 20f, 40f), RolePortraitLayout.FitUniformHeight(12, 24, 10, 20, 44, 48, 40));
    Equal((12f, 28f, 40f, 40f), RolePortraitLayout.FitUniformHeight(30, 30, 10, 20, 44, 48, 40));
    Equal((10f, 46f, 44f, 22f), RolePortraitLayout.FitUniformHeight(80, 40, 10, 20, 44, 48, 40));
});
Check("portrait transient poses respect word and camel-case boundaries", () =>
{
    foreach (string pose in new[]
    {
        null, "", "archer_soldier_idle", "archer_soldier_idle_deadlands",
        "archer_soldier_deadlands_0", "white_cat", "waterfall_bg", "CatHitch",
    })
        if (RolePortraitLayout.IsTransientPose(pose))
            throw new Exception($"Unexpected transient pose: '{pose}'");

    foreach (string pose in new[]
    {
        "archer_die_0", "KnightDie", "knight_death", "ghost_dead_1", "cat_hit_0", "CatHit",
        "cat_sleep_01_norselands", "ninja_slash", "ninja_attacking", "KnightDieBack", "white_cat_hit",
    })
        if (!RolePortraitLayout.IsTransientPose(pose))
            throw new Exception($"Expected transient pose: '{pose}'");
});
Check("portrait clip scoring prefers clean role-specific standing clips", () =>
{
    static int Score(string key, string clip) => RolePortraitLayout.ScorePortraitClip(key, clip, null, false);
    const string fisher = "ninja.fisher";
    Equal(10, Score(fisher, "fisher_idle"));
    Equal(8, Score(fisher, "fisher_fishing_idle"));
    Equal(6, Score(fisher, "fisher"));
    Equal(4, Score(fisher, "idle"));
    foreach (string clip in new[]
    {
        null, "", "ninja_fisher_transition", "fisher_ninja_transition", "Fisher_Transition",
        "fisher_fishing_catch", "fisher_fishing_throw", "fisher_run", "fisher_hit_0",
    })
        if (Score(fisher, clip) != 0)
            throw new Exception($"Expected portrait clip to be skipped: '{clip}'");
    Equal(0, RolePortraitLayout.ScorePortraitClip(fisher, "fisher_run", "run", overridden: true));
    Equal(true, Score("ninja.attack", "ninja_idle") > 0);
    Equal(0, Score("ninja.attack", "merchant_ninja_idle_bamboo"));
    Equal(0, Score("ninja.attack", "fisher_idle"));

    foreach (string key in new[] { "follower.deadlands", "crossbowman" })
    {
        Equal(5, RolePortraitLayout.ScorePortraitClip(key, "archer_soldier_idle_deadlands",
            "archer_soldier_idle", overridden: true));
        Equal(5, RolePortraitLayout.ScorePortraitClip(key, "archer_soldier_deadlands_0",
            "archer_soldier_idle", overridden: true));
    }
});
Check("hero shoulder keeps its horizontal anchor at nondefault heights", () =>
{
    var normal = HeroArcherMotion.ClothRootLocal(0, 0, false);
    try
    {
        HeroArcherMotion.ScaleMultiplierProvider = () => 1.5f;
        var facingRight = HeroArcherMotion.ClothRootLocal(0, 0, false);
        var facingLeft = HeroArcherMotion.ClothRootLocal(0, 0, true);
        Equal(normal.X, facingRight.X);
        Equal(-normal.X, facingLeft.X);
        Equal(normal.Y * 1.5f, facingRight.Y);
        Equal(facingRight.Y, facingLeft.Y);
    }
    finally { HeroArcherMotion.ScaleMultiplierProvider = null; }
});

Check("Mover demand follows scale ownership across world, disable and unbind", () =>
{
    World(6);
    var mover = Actor();
    GreekScaleScope.ApplyY(mover.transform, 1.2f);
    GreekScaleScope.Register(mover, 1.2f);
    Equal(false, GreekScaleScope.HasMoverScaleDemand);
    Equal(false, GreekScaleScope.TryGetActiveScaleRequest(mover.Pointer, out _));
    Custom(mover, 1f);
    Equal(false, GreekScaleScope.HasMoverScaleDemand);
    Equal(false, GreekScaleScope.TryGetActiveScaleRequest(mover.Pointer, out _));
    Custom(mover, .95f);
    Equal(true, GreekScaleScope.HasMoverScaleDemand);
    Custom(mover, 1f);
    Equal(1f, mover.transform.localScale.y);
    Equal(false, GreekScaleScope.HasMoverScaleDemand);
    Custom(mover, .95f);
    Equal(true, GreekScaleScope.HasMoverScaleDemand);
    GreekScaleScope.ClearCustomRoleY(mover.transform);
    Equal(1f, mover.transform.localScale.y);
    Equal(false, GreekScaleScope.HasMoverScaleDemand);

    var nonUnitNative = new GameObject("Knight").AddComponent<Mover>();
    nonUnitNative.transform.localScale = new(1f, .8f, 1f);
    Custom(nonUnitNative, 1f);
    Equal(1f, nonUnitNative.transform.localScale.y);
    Equal(false, GreekScaleScope.HasMoverScaleDemand);
    ModConfig.Enabled.Value = false;
    World(6);
    Equal(.8f, nonUnitNative.transform.localScale.y);
    Equal(false, GreekScaleScope.HasMoverScaleDemand);
    ModConfig.Enabled.Value = true;
    World(6);
    GreekScaleScope.ClearCustomRoleY(nonUnitNative.transform);
    Equal(.8f, nonUnitNative.transform.localScale.y);

    World(BiomeHolder.GreeceBiomeIndex);
    Equal(true, GreekScaleScope.HasMoverScaleDemand);
    ModConfig.Enabled.Value = false;
    World(BiomeHolder.GreeceBiomeIndex);
    Equal(false, GreekScaleScope.HasMoverScaleDemand);
    ModConfig.Enabled.Value = true;
    World(BiomeHolder.GreeceBiomeIndex);
    Equal(true, GreekScaleScope.HasMoverScaleDemand);
    GreekScaleScope.Unregister(mover);
    Equal(false, GreekScaleScope.HasMoverScaleDemand);
    GreekScaleScope.Register(mover, 1.2f);
    Equal(true, GreekScaleScope.HasMoverScaleDemand);
    GreekScaleScope.Restore(mover.transform);
    Equal(false, GreekScaleScope.HasMoverScaleDemand);
});
Check("Mover dispatch repairs Y immediately and rejects reused pointers", () =>
{
    World(6);
    var mover = new GameObject("Berserker").AddComponent<Mover>();
    Custom(mover, .95f);
    Equal(true, GreekScaleScope.TryGetActiveScaleRequest(mover.Pointer, out var request));
    mover.transform.localScale = new(-1f, 1f, 2f);
    Vector3.IndexerCalls = 0;
    GreekScaleScope.MaintainFromDispatch(request, mover.Pointer, mover);
    Equal(0, Vector3.IndexerCalls);
    Equal(new Vector3(-1f, .95f, 2f), mover.transform.localScale);

    var replacement = Actor();
    replacement.Pointer = mover.Pointer;
    replacement.transform.Pointer = mover.transform.Pointer;
    replacement.gameObject.Pointer = mover.gameObject.Pointer;
    mover.transform.localScale = new(-1f, 1f, 2f);
    GreekScaleScope.MaintainFromDispatch(request, replacement.Pointer, replacement);
    Equal(1f, replacement.transform.localScale.y);
    Equal(1f, mover.transform.localScale.y);

    mover.transform.Pointer = IntPtr.Zero;
    Time.frameCount += 300;
    GreekScaleScope.Tick();
    Equal(false, GreekScaleScope.HasMoverScaleDemand);
    Equal(false, GreekScaleScope.TryGetActiveScaleRequest(mover.Pointer, out _));
    Custom(replacement, .9f);
    replacement.transform.localScale = new(1f, 1f, 1f);
    GreekScaleScope.MaintainFromDispatch(request, replacement.Pointer, replacement);
    Equal(1f, replacement.transform.localScale.y);
    GreekScaleScope.ClearCustomRoleY(replacement.transform);
    Equal(false, GreekScaleScope.HasMoverScaleDemand);
});
Check("failed first scale write keeps Mover demand until restoration resolves it", () =>
{
    World(6);
    var mover = Actor();
    mover.transform.FailWrite = true;
    Custom(mover, .95f);
    Equal(1f, mover.transform.localScale.y);
    Equal(true, GreekScaleScope.HasMoverScaleDemand);
    ModConfig.Enabled.Value = false;
    World(6);
    Equal(1f, mover.transform.localScale.y);
    Equal(false, GreekScaleScope.HasMoverScaleDemand);
    GreekScaleScope.ClearCustomRoleY(mover.transform);
    ModConfig.Enabled.Value = true;
    World(6);
});

Check("all-world Y, facing and depth preserved, custom-only reset", () =>
{
    World(1);
    var mover = Actor();
    mover.transform.localScale = new(-1, .8f, 1.4f);
    Custom(mover, 1.35f);
    Equal(1.35f, mover.transform.localScale.y);
    mover.transform.localScale = new(1, .9f, 2f);
    GreekScaleScope.Maintain(mover);
    Equal(1.35f, mover.transform.localScale.y);
    GreekScaleScope.ClearCustomRoleY(mover.transform);
    Equal(.8f, mover.transform.localScale.y);
    Equal(1f, mover.transform.localScale.x);
    Equal(2f, mover.transform.localScale.z);
    Equal(false, GreekScaleScope.TryGet(mover, out _));
});
Check("scope toggling and historical Egypt calibration", () =>
{
    World(6);
    var mover = Actor();
    mover.transform.localScale = new(1, .9f, 1);
    GreekScaleScope.ApplyYEgypt(mover.transform, .775f);
    GreekScaleScope.RegisterEgypt(mover, .775f);
    Custom(mover, 1.25f);
    ModConfig.Enabled.Value = false;
    World(6);
    Equal(.9f, mover.transform.localScale.y);
    ModConfig.Enabled.Value = true;
    World(6);
    Equal(1.25f, mover.transform.localScale.y);
    GreekScaleScope.ClearCustomRoleY(mover.transform);
    Equal(.775f, mover.transform.localScale.y);
    Equal(true, GreekScaleScope.TryGet(mover, out var y));
    Equal(.775f, y);
    World(1);
    Equal(.9f, mover.transform.localScale.y);
});
Check("Greek Cerberus Anubis scales immediately and resets to native height", () =>
{
    World(5);
    var mover = new GameObject("Anubis_Warrior_egypt_CerberusSummon").AddComponent<Mover>();
    mover.transform.localScale = new(-1, 1, 1);
    GreekScaleScope.ApplyYEgypt(mover.transform, .775f);
    Equal(1f, mover.transform.localScale.y);
    Custom(mover, 1.3f);
    Equal(1.3f, mover.transform.localScale.y);
    GreekScaleScope.ClearCustomRoleY(mover.transform);
    Equal(1f, mover.transform.localScale.y);
    Equal(-1f, mover.transform.localScale.x);
});
Check("legacy writes update suspended calibration and late guard uses override", () =>
{
    World(BiomeHolder.GreeceBiomeIndex);
    var mover = Actor();
    GreekScaleScope.ApplyY(mover.transform, 1.075f);
    Custom(mover, 1.3f);
    GreekScaleScope.ApplyY(mover.transform, 1.15f);
    Equal(1.3f, mover.transform.localScale.y);
    World(0);
    mover.transform.localScale = new(-1, 1, 1);
    GreekScaleScope.MaintainRegisteredY();
    Equal(1.3f, mover.transform.localScale.y);
    World(BiomeHolder.GreeceBiomeIndex);
    GreekScaleScope.ClearCustomRoleY(mover.transform);
    Equal(1.15f, mover.transform.localScale.y);
    Equal(false, GreekScaleScope.TryGet(mover, out _));
});
Check("a custom-only pooled root can take a fresh native baseline", () =>
{
    World(0);
    var mover = Actor();
    mover.transform.localScale = new(-1f, .8f, 1f);
    Custom(mover, 1.4f);
    // Release before OnEnable, then let the new pooled life set its own height.
    GreekScaleScope.ClearCustomRoleY(mover.transform);
    Equal(.8f, mover.transform.localScale.y);
    mover.transform.localScale = new(1f, .95f, 2f);
    Custom(mover, 1.25f);
    GreekScaleScope.ClearCustomRoleY(mover.transform);
    Equal(.95f, mover.transform.localScale.y);
    Equal(1f, mover.transform.localScale.x);
    Equal(2f, mover.transform.localScale.z);
});
Check("late Egypt registration becomes the calibration of a custom-only actor", () =>
{
    World(6);
    var mover = Actor();
    Custom(mover, 1.4f);
    GreekScaleScope.ApplyYEgypt(mover.transform, .775f);
    GreekScaleScope.RegisterEgypt(mover, .775f);
    Equal(1.4f, mover.transform.localScale.y);
    GreekScaleScope.ClearCustomRoleY(mover.transform);
    Equal(.775f, mover.transform.localScale.y);
    Equal(true, GreekScaleScope.TryGet(mover, out var y));
    Equal(.775f, y);
});
Check("clear after a setter commits and throws preserves native Y", () =>
{
    World(0);
    var mover = Actor();
    mover.transform.localScale = new(-1f, .9f, 1.4f);
    mover.transform.FailWrite = true;
    mover.transform.CommitBeforeFailure = true;
    Custom(mover, 1.4f);
    Equal(1.4f, mover.transform.localScale.y);
    GreekScaleScope.ClearCustomRoleY(mover.transform);
    Equal(.9f, mover.transform.localScale.y);
    Equal(1.4f, mover.transform.localScale.z);
});
Check("wallet and non-actor axes are protected", () =>
{
    World(BiomeHolder.GreeceBiomeIndex);
    var wallet = Actor();
    GreekScaleScope.ApplyScaleXyAllWorlds(wallet.transform, new(2f, 1.2f, 1f));
    Custom(wallet, 1.55f);
    GreekScaleScope.ClearCustomRoleY(wallet.transform);
    Equal(1.2f, wallet.transform.localScale.y);
    var other = Actor();
    GreekScaleScope.ApplyScale(other.transform, new(2f, 1.4f, 2f));
    Custom(other, 1.55f);
    Equal(1.4f, other.transform.localScale.y);
});
Check("catalog contains each group and honors world visibility", () =>
{
    Equal(87, RoleScaleCatalog.Entries.Count);
    Equal(87, RoleScaleCatalog.Entries.Select(row => row.Key).Distinct().Count());
    Equal(6, RoleScaleCatalog.Entries.Select(row => row.Group).Distinct().Count());
    foreach (string key in new[] { "sultan", "crossbow", "general", "musketeer", "samurai" })
    {
        var merc = RoleScaleCatalog.Find("mod.merc_" + key);
        Equal(RoleScaleGroup.ModArt, merc.Group);
        foreach (int biome in new[] { 0, 1, 2, 3, 5, 6 })
        {
            Equal(true, merc.IsVisible(biome));
            Equal(1f, merc.DefaultForWorld(biome));
        }
    }
    Equal(true, RoleScaleCatalog.Find("worker.norse").IsVisible(6));
    Equal(false, RoleScaleCatalog.Find("worker.egypt").IsVisible(5));
    Equal(true, RoleScaleCatalog.Find("pet.cat_norse").IsVisible(5));
    Equal(true, RoleScaleCatalog.Find("pet.cat_norse").IsVisible(6));
    Equal(1f, RoleScaleCatalog.Find("pet.cat_norse").DefaultForWorld(6));
    Equal(false, RoleScaleCatalog.Find("pet.cat_egypt").IsVisible(5));
    Equal(1.25f, RoleScaleCatalog.Find("pet.cat_egypt").DefaultForWorld(5));
    Equal(1f, RoleScaleCatalog.Find("pet.cat_egypt").DefaultForWorld(6));
    var anubis = RoleScaleCatalog.Find("summon.anubis_egypt");
    Equal(.775f, anubis.DefaultForWorld(6));
    Equal(.775f, anubis.DefaultForWorld(-1));
    Equal(1f, anubis.DefaultForWorld(5));
    Equal(1f, anubis.DefaultForWorld(0));
    foreach (int biome in new[] { 0, 1, 2, 3, 5, 6 })
    {
        Equal(true, RoleScaleCatalog.Find("javelin.egypt").IsVisible(biome));
        Equal(true, RoleScaleCatalog.Find("summon.anubis_egypt").IsVisible(biome));
    }
    Equal(1f, RoleScaleCatalog.Find("pet.dog").DefaultForWorld(0));
    Equal(1.3f, RoleScaleCatalog.Find("pet.dog").DefaultForWorld(5));
});
Check("mailbox birds and split ghost roles have independent catalog entries", () =>
{
    foreach (var (key, label, group) in new[]
    {
        ("mod.metro_trooper", "现代突击步兵", RoleScaleGroup.ModArt),
        ("mod.metro_engineer", "战地工程兵", RoleScaleGroup.ModArt),
        ("mod.farm_pigeon", "农场信鸽", RoleScaleGroup.ModArt),
        ("mod.farm_albatross", "农场信天翁", RoleScaleGroup.ModArt),
        ("summon.ghost_knight_greece", "亡灵骑士 · 希腊", RoleScaleGroup.SummonsNpcs),
        ("summon.ghost_archer_greece", "亡灵随从弓手 · 希腊", RoleScaleGroup.SummonsNpcs),
        ("summon.ghost_knight_norse", "亡灵骑士 · 北欧", RoleScaleGroup.SummonsNpcs),
        ("summon.ghost_archer_norse", "亡灵随从弓手 · 北欧", RoleScaleGroup.SummonsNpcs),
    })
    {
        var entry = RoleScaleCatalog.Find(key);
        Equal(label, entry.Name);
        Equal(group, entry.Group);
        Equal(1f, entry.DefaultY);
        foreach (int biome in new[] { 0, 1, 2, 3, 5, 6 }) Equal(true, entry.IsVisible(biome));
    }
    Equal(null, RoleScaleCatalog.Find("summon.ghost_greece"));
    Equal(null, RoleScaleCatalog.Find("summon.ghost_norse"));
});
Check("follower and shaduf labels retain their scale and world contracts", () =>
{
    foreach (var (style, label, y) in new[]
    {
        ("medieval", "中世纪", .70f * 32f / 20f * .95f), ("deadlands", "死地", 1.15f),
        ("shogun", "幕府", 1f), ("greece", "希腊", 1f), ("norse", "北欧", 1.15f), ("egypt", "埃及", 1f),
    })
    {
        var entry = RoleScaleCatalog.Find("follower." + style);
        Equal("骑士随从弓手 · " + label, entry.Name);
        Equal(RoleScaleGroup.Knights, entry.Group);
        Equal(y, entry.DefaultY);
    }
    var shaduf = RoleScaleCatalog.Find("shaduf.egypt");
    Equal("灌溉工 · 埃及", shaduf.Name);
    Equal(RoleScaleGroup.Basic, shaduf.Group);
    Equal(1f, shaduf.DefaultY);
    Equal(true, shaduf.IsVisible(6));
    Equal(false, shaduf.IsVisible(5));
});
Check("ghost dispatch preserves leader priority and Anubis precedence", () =>
{
    string runtime = ReadSource("il2cpp/RoleScaleRuntime.cs");
    Equal(true, Regex.IsMatch(runtime, @"WarriorGhostLeader\s*=>\s*GhostLeaderRole\(unit\.Root\),\s*WarriorGhost\s*=>\s*GhostArcherRole\(unit\.Root\)"));
    Equal(true, Regex.IsMatch(runtime, """GhostLeaderRole\(GameObject root\)\s*\{\s*if \(HasName\(root, "Anubis_Warrior_egypt"\)\) return "summon\.anubis_egypt";"""));
});
Check("portrait fallback uses isolated animation sampling and keeps ghost and cat variants separate", () =>
{
    string source = ReadSource("il2cpp/RolePortraitCache.cs");
    Equal(false, Regex.IsMatch(source, @"\bInstantiate\s*(?:<|\()"));
    Equal(true, source.Contains("scratchRoot.AddComponent<Animator>()"));
    Equal(true, source.Contains("clip.SampleAnimation(scratchRoot, 0f)"));
    Equal(true, source.Contains("UnityEngine.Object.Destroy(scratchRoot)"));
    Equal(true, source.Contains("PatchRoles_KnightStyle.GetSoldierController(styleIndex)"));
    Equal(true, source.Contains("FindCatPrefab(holder, egypt: false)"));
    Equal(true, source.Contains("FindCatPrefab(holder, egypt: true)"));
    Equal(true, source.Contains("Resources.Load<GameObject>(CharacterPath + \"Egypt/JavelinThrower\")"));
    foreach (string path in new[]
    {
        "Greece/Warrior_Ghost_Leader_Greece", "Greece/Warrior_Ghost_Greece",
        "Norselands/Warrior_Ghost_Leader_norselands", "Norselands/Warrior_Ghost_norselands",
    })
        Equal(true, source.Contains(path));
});
Check("slider clamps and rounds on the 0.025 grid", () =>
{
    Equal(.5f, RoleScaleCatalog.Normalize(.1f));
    Equal(1.6f, RoleScaleCatalog.Normalize(2f));
    Equal(1.125f, RoleScaleCatalog.Normalize(1.132f));
    Equal(1.15f, RoleScaleCatalog.Normalize(1.143f));
    Equal(1f, RoleScaleCatalog.Normalize(float.NaN));
});
Check("persistence replaces file, keeps only supported overrides and tolerates damage", () =>
{
    string dir = Directory.CreateTempSubdirectory("role-scale-").FullName;
    try
    {
        string path = Path.Combine(dir, RoleScaleStore.FileName);
        var store = new RoleScaleStore(path);
        Equal(true, store.Set("worker.norse", 1.143f));
        Equal(false, store.Set("not-a-role", 1.5f));
        store.Save();
        var reloaded = new RoleScaleStore(path);
        Equal(true, reloaded.TryGet("worker.norse", out var y));
        Equal(1.15f, y);
        Equal(true, reloaded.Reset("worker.norse"));
        reloaded.Save();
        Equal("{}", File.ReadAllText(path));
        Equal(0, Directory.GetFiles(dir, "*.tmp").Length);
        File.WriteAllText(path, "{broken");
        var damaged = new RoleScaleStore(path);
        Equal(false, damaged.TryGet("worker.norse", out _));
        Equal(true, damaged.Set("worker.norse", 1.2f));
        damaged.Save();
        Equal(true, new RoleScaleStore(path).TryGet("worker.norse", out _));
    }
    finally { Directory.Delete(dir, recursive: true); }
});
Check("loading ignores invalid entries and reset-all persists", () =>
{
    string dir = Directory.CreateTempSubdirectory("role-scale-").FullName;
    try
    {
        string path = Path.Combine(dir, RoleScaleStore.FileName);
        File.WriteAllText(path, """{"worker.norse":1.125,"worker.egypt":9,"worker.greece":"bad","future.role":1.3}""");
        var store = new RoleScaleStore(path);
        Equal(true, store.TryGet("worker.norse", out var y));
        Equal(1.125f, y);
        Equal(true, store.TryGet("worker.egypt", out y));
        Equal(1.6f, y);
        Equal(false, store.TryGet("worker.greece", out _));
        Equal(false, store.TryGet("future.role", out _));
        Equal(true, store.ResetAll());
        store.Save();
        Equal(false, new RoleScaleStore(path).HasOverrides);
    }
    finally { Directory.Delete(dir, recursive: true); }
});
Check("legacy ghost scales fan out and save only after an edit", () =>
{
    string dir = Directory.CreateTempSubdirectory("role-scale-ghost-").FullName;
    try
    {
        string path = Path.Combine(dir, RoleScaleStore.FileName);
        void Expect(RoleScaleStore store, string key, float expected)
        {
            Equal(true, store.TryGet(key, out float y));
            Equal(expected, y);
        }

        const string legacy = """{"summon.ghost_greece":1.132,"summon.ghost_norse":9}""";
        File.WriteAllText(path, legacy);
        var store = new RoleScaleStore(path);
        Expect(store, "summon.ghost_knight_greece", 1.125f);
        Expect(store, "summon.ghost_archer_greece", 1.125f);
        Expect(store, "summon.ghost_knight_norse", 1.6f);
        Expect(store, "summon.ghost_archer_norse", 1.6f);
        Equal(false, store.Dirty);
        store.Save();
        Equal(legacy, File.ReadAllText(path));
        Equal(true, store.Set("mod.farm_pigeon", 1.2f));
        store.Save();
        using var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        Equal(false, saved.RootElement.TryGetProperty("summon.ghost_greece", out _));
        Equal(false, saved.RootElement.TryGetProperty("summon.ghost_norse", out _));
        Expect(new RoleScaleStore(path), "summon.ghost_archer_norse", 1.6f);

        foreach (string json in new[]
        {
            """{"summon.ghost_knight_greece":1.4,"summon.ghost_greece":-1,"summon.ghost_norse":1.1,"summon.ghost_archer_norse":0.9}""",
            """{"summon.ghost_greece":-1,"summon.ghost_knight_greece":1.4,"summon.ghost_archer_norse":0.9,"summon.ghost_norse":1.1}""",
        })
        {
            File.WriteAllText(path, json);
            store = new RoleScaleStore(path);
            Expect(store, "summon.ghost_knight_greece", 1.4f);
            Expect(store, "summon.ghost_archer_greece", .5f);
            Expect(store, "summon.ghost_knight_norse", 1.1f);
            Expect(store, "summon.ghost_archer_norse", .9f);
            Equal(false, store.Dirty);
        }

        File.WriteAllText(path, """{"summon.ghost_greece":"NaN","summon.ghost_norse":1e80,"summon.ghost_knight_greece":1.4}""");
        store = new RoleScaleStore(path);
        Equal(null, store.LoadError);
        Expect(store, "summon.ghost_knight_greece", 1.4f);
        Equal(false, store.TryGet("summon.ghost_archer_greece", out _));
        Equal(false, store.TryGet("summon.ghost_knight_norse", out _));
        Equal(false, store.TryGet("summon.ghost_archer_norse", out _));
        Equal(true, store.Reset("summon.ghost_knight_greece"));
        store.Save();
        Equal("{}", File.ReadAllText(path));
    }
    finally { Directory.Delete(dir, recursive: true); }
});
Check("non-Greek late guard tracks only custom-overridden movers", () =>
{
    World(0);
    var greekOnly = Actor();
    GreekScaleScope.ApplyY(greekOnly.transform, 1.075f);
    GreekScaleScope.Register(greekOnly, 1.075f);
    var customActor = Actor();
    Custom(customActor, 1.3f);
    greekOnly.transform.localScale = new(1f, 0.9f, 1f);
    customActor.transform.localScale = new(1f, 1f, 1f);
    GreekScaleScope.MaintainRegisteredY();
    Equal(0.9f, greekOnly.transform.localScale.y);
    Equal(1.3f, customActor.transform.localScale.y);
    GreekScaleScope.ClearCustomRoleY(customActor.transform);
    customActor.transform.localScale = new(1f, 1f, 1f);
    GreekScaleScope.MaintainRegisteredY();
    Equal(1f, customActor.transform.localScale.y);
});
Console.WriteLine($"{passed} passed");
