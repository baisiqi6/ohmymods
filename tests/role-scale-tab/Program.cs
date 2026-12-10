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

Check("role-scale Harmony patches target only native game types", () =>
{
    const string relativePath = "il2cpp/RoleScaleRuntime.cs";
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory != null && !File.Exists(Path.Combine(directory.FullName, relativePath)))
        directory = directory.Parent;
    if (directory == null) throw new FileNotFoundException(relativePath);

    var nativeTargets = new HashSet<string>(StringComparer.Ordinal)
    {
        "Worker", "Peasant", "WarriorPeasant", "Farmer", "Archer", "Pikeman", "Ninja", "Berserker",
        "Knight", "WarriorGhostLeader", "WarriorGhost", "Banker", "Hermit", "Dog", "Cat", "Deer",
        "ShadufWorker", "JavelinThrower", "Managers",
    };
    string source = File.ReadAllText(Path.Combine(directory.FullName, relativePath));
    var patches = Regex.Matches(source, @"\bHarmonyPatch(?:Attribute)?\s*\(\s*typeof\s*\(\s*([^)]*)\)");
    if (patches.Count == 0) throw new Exception($"No typed Harmony patches found in {relativePath}");

    var unexpected = patches.Select(patch => patch.Groups[1].Value.Trim())
        .Where(target => !nativeTargets.Contains(target)).Distinct().ToArray();
    if (unexpected.Length > 0)
        throw new Exception($"Non-native Harmony targets in {relativePath}: {string.Join(", ", unexpected)}");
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
    Equal(76, RoleScaleCatalog.Entries.Count);
    Equal(76, RoleScaleCatalog.Entries.Select(row => row.Key).Distinct().Count());
    Equal(6, RoleScaleCatalog.Entries.Select(row => row.Group).Distinct().Count());
    Equal(true, RoleScaleCatalog.Find("worker.norse").IsVisible(6));
    Equal(false, RoleScaleCatalog.Find("worker.egypt").IsVisible(5));
    Equal(true, RoleScaleCatalog.Find("pet.cat_norse").IsVisible(5));
    Equal(.775f, RoleScaleCatalog.Find("summon.anubis_egypt").DefaultY);
    Equal(1f, RoleScaleCatalog.Find("pet.dog").DefaultForWorld(0));
    Equal(1.3f, RoleScaleCatalog.Find("pet.dog").DefaultForWorld(5));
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
