using KingdomEnhancedMod;

// Pure biome policy regression for Issue #383. Compile for PC and with DefineConstants=ANDROID.
internal static class Program
{
    private static int Main()
    {
#if ANDROID
        Console.WriteLine("mode: ANDROID (Greek-only preservation)");
        const bool egyptSupported = false;
#else
        Console.WriteLine("mode: PC (Greece and Egypt)");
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

        Console.WriteLine($"RESULT: {passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
