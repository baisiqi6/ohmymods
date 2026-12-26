using KingdomEnhancedMod;

// Compile for PC, Android 2.4.0 (ANDROID), and Android 2.4.5 (ANDROID + KTC_GAME_248).
internal static class Program
{
    private static int Main()
    {
#if ANDROID && !KTC_GAME_248 && !KTC_GAME_250
        Console.WriteLine("mode: ANDROID 2.4.0 (Greece only)");
        const bool egyptSupported = false;
#else
#if ANDROID
        Console.WriteLine("mode: ANDROID (Greece and Egypt)");
#else
        Console.WriteLine("mode: PC (Greece and Egypt)");
#endif
        const bool egyptSupported = true;
#endif

        var cases = new (int Biome, int Greece, bool Expected, string Label)[]
        {
            (5, 5, true, "Greece"),
            (7, 7, true, "shifted Greece"),
            (6, 6, true, "shifted Greece takes precedence over Egypt"),
            (6, 5, egyptSupported, "Egypt"),
            (3, 5, false, "native Norse stays on the vanilla path"),
            (0, 5, false, "Europe"),
            (1, 5, false, "Shogun"),
            (2, 5, false, "Dead Lands"),
            (4, 5, false, "unsupported biome 4"),
            (7, 5, false, "unsupported biome 7"),
            (-1, 5, false, "invalid biome"),
            (-1, -1, false, "invalid biome is rejected even when it matches Greece"),
        };

        int passed = 0;
        int failed = 0;

        void Check(bool condition, string label)
        {
            if (condition) { passed++; Console.WriteLine("PASS " + label); }
            else { failed++; Console.WriteLine("FAIL " + label); }
        }

        Check(ShieldWallTotemPolicy.EgyptBiomeIndex == WorldShopPlan.EgyptBiomeIndex
            && WorldShopPlan.EgyptBiomeIndex == 6, "Egypt index is 6 in both policies");

        foreach (var (biome, greece, expected, label) in cases)
        {
            bool actual = ShieldWallTotemPolicy.IsSupportedBiome(biome, greece);
            Check(actual == expected, $"{label} ({biome}, {greece}): expected {expected}, got {actual}");
        }

        Check(!ShieldWallTotemPolicy.AllowsTransplantedShieldWallWorker(true, true, false),
            "transplanted shield wall rejects an unshielded worker");
        Check(ShieldWallTotemPolicy.AllowsTransplantedShieldWallWorker(true, true, true),
            "transplanted shield wall accepts a shielded worker");
        Check(ShieldWallTotemPolicy.AllowsTransplantedShieldWallWorker(true, false, false),
            "other formations retain native worker eligibility");
        Check(ShieldWallTotemPolicy.AllowsTransplantedShieldWallWorker(false, true, false),
            "native Norse shield wall retains native worker eligibility");

        Check(ShieldWallTotemPolicy.AllowsTransplantedShieldWallArcher(true, true, true, true),
            "transplanted shield wall accepts a shielded Norse knight follower");
        Check(!ShieldWallTotemPolicy.AllowsTransplantedShieldWallArcher(true, true, false, true),
            "transplanted shield wall rejects an unshielded Norse knight follower");
        Check(!ShieldWallTotemPolicy.AllowsTransplantedShieldWallArcher(true, true, true, false),
            "transplanted shield wall rejects shielded archers with a non-Norse knight or no knight");
        Check(ShieldWallTotemPolicy.AllowsTransplantedShieldWallArcher(true, false, false, false),
            "other formations retain native archer eligibility");
        Check(ShieldWallTotemPolicy.AllowsTransplantedShieldWallArcher(false, true, false, false),
            "native Norse shield wall retains native archer eligibility");

        Check(ShieldWallTotemPolicy.ShouldAbortEmptyActiveShieldWall(true, false),
            "active shield wall aborts when all units are gone");
        Check(!ShieldWallTotemPolicy.ShouldAbortEmptyActiveShieldWall(true, true),
            "active shield wall keeps rallying while it has units");
        Check(!ShieldWallTotemPolicy.ShouldAbortEmptyActiveShieldWall(false, false),
            "empty passive shield wall is unaffected");

        foreach (var (baseSlots, eligible, expected) in new (int, int, int)[]
        {
            (5, 0, 5), (5, 3, 5), (5, 5, 5), (5, 6, 6), (5, 8, 8), (5, 11, 11),
            (5, 12, 12), (5, 13, 12), (5, 20, 12), (5, 25, 12), (0, 3, 5), (0, 9, 9),
            (-1, 0, 5), (6, 4, 6), (12, 0, 12), (14, 3, 14),
        })
            Check(ShieldWallTotemPolicy.ComputeShieldWallSlotCount(baseSlots, eligible) == expected,
                $"shield wall slots ({baseSlots}, {eligible}) = {expected}");

        var cache = new ShieldWallPollCache();
        var left = new IntPtr(1);
        var right = new IntPtr(2);
        var world = new IntPtr(10);
        var nextWorld = new IntPtr(11);

        cache.Store(left, world, 2f, true);
        cache.Store(right, world, 2f, false);
        Check(cache.TryGet(left, world, 2.125f, out bool leftResult) && leftResult, "true result hits within 0.25s");
        Check(cache.TryGet(right, world, 2.125f, out bool rightResult) && !rightResult, "second activator independently caches false");
        Check(!cache.TryGet(left, world, 2.25f, out _), "repeated hits do not extend the 0.25s TTL");

        cache.Store(left, world, 3f, true);
        cache.Store(right, world, 3f, false);
        cache.Invalidate(left);
        Check(!cache.TryGet(left, world, 3f, out _) && cache.TryGet(right, world, 3f, out _),
            "invalidation immediately removes only the affected activator");
        Check(!cache.TryGet(right, nextWorld, 3f, out _), "world change invalidates cached results");
        cache.Store(right, nextWorld, 3f, true);
        Check(cache.TryGet(right, nextWorld, 3f, out rightResult) && rightResult, "new world records its own result");
        Check(!cache.TryGet(right, nextWorld, 0f, out _), "time rollback invalidates a newer result");
        Check(!cache.TryGet(right, nextWorld, 3f, out _), "a rolled-back result cannot become valid again");

        cache.Clear();
        for (int i = 1; i <= 17; i++)
            cache.Store(new IntPtr(i), world, 1f, true);
        int hits = 0;
        for (int i = 1; i <= 17; i++)
            if (cache.TryGet(new IntPtr(i), world, 1f, out _)) hits++;
        Check(hits <= 16 && cache.TryGet(new IntPtr(17), world, 1f, out _), "cache remains bounded and newest entry hits");
        cache.Clear();
        Check(!cache.TryGet(new IntPtr(17), world, 1f, out _), "clear removes all entries");

        cache.Store(IntPtr.Zero, world, 1f, true);
        cache.Store(left, world, float.NaN, true);
        cache.Store(right, world, 1f, true);
        cache.Store(right, world, float.PositiveInfinity, false);
        Check(!cache.TryGet(IntPtr.Zero, world, 1f, out _) && !cache.TryGet(left, world, 1f, out _)
            && !cache.TryGet(right, world, float.NaN, out _)
            && cache.TryGet(right, world, 1f, out rightResult) && rightResult, "zero pointers and nonfinite times cannot store or hit");

        Console.WriteLine($"RESULT: {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
