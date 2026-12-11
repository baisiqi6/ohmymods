using KingdomEnhancedMod;

// Pure world/slot plan regression for Issues #255, #383 and #482.
// Compile for PC (<2.5.0), PC 2.5.0+ (KTC_GAME_250), Android 2.4.0 (ANDROID), and Android 2.4.5 (ANDROID + KTC_GAME_248).
internal static class Program
{
    private static int _pass;
    private static int _fail;

    private static void Check(bool condition, string label)
    {
        if (condition) { _pass++; Console.WriteLine("PASS " + label); }
        else { _fail++; Console.WriteLine("FAIL " + label); }
    }

    private static int Main()
    {
#if ANDROID && !KTC_GAME_248 && !KTC_GAME_250
        Console.WriteLine("mode: ANDROID 2.4.0 (no Egypt)");
#elif ANDROID
        Console.WriteLine("mode: ANDROID 2.4.5+ (Egypt and cross-world Javelin)");
#elif KTC_GAME_250
        Console.WriteLine("mode: PC 2.5.0+ (world shop extension with Javelin)");
#else
        Console.WriteLine("mode: PC (world shop extension)");
#endif

        Check(WorldShopPlan.EuropeBiomeIndex == 0, "Europe index 0");
        Check(WorldShopPlan.ShogunBiomeIndex == 1, "Shogun index 1");
        Check(WorldShopPlan.DeadLandsBiomeIndex == 2, "DeadLands index 2");
        Check(WorldShopPlan.NorseBiomeIndex == 3, "Norse index 3");
        Check(WorldShopPlan.EgyptBiomeIndex == 6, "Egypt index 6");

        var greece = WorldShopPlan.Get(5, 5);
        Check(greece.Ninja && greece.Berserker && greece.Greece && greece.Any,
            "Greek keeps existing ninja + berserker adaptation");

        var europe = WorldShopPlan.Get(0, 5);
        Check(europe.Ninja && europe.Berserker && !europe.Greece, "Europe: ninja 7/8 + berserker 12/13");

        var shogun = WorldShopPlan.Get(1, 5);
        Check(!shogun.Ninja && shogun.Berserker, "Shogun: berserker only (native ninja kept)");

        var dead = WorldShopPlan.Get(2, 5);
        Check(dead.Ninja && dead.Berserker, "DeadLands: ninja + berserker");

        var norse = WorldShopPlan.Get(3, 5);
        Check(norse.Ninja && !norse.Berserker, "Norse: ninja only (native berserker kept)");

        var egypt = WorldShopPlan.Get(6, 5);
#if ANDROID && !KTC_GAME_248 && !KTC_GAME_250
        Check(!egypt.Any && !egypt.Greece, "Android 2.4.0: Egypt stays unexpanded");
#else
        Check(egypt.Ninja && egypt.Berserker && !egypt.Greece && egypt.Any,
            "Egypt: ninja 7/8 + berserker 12/13 without Greek-only behavior");
#endif

        foreach (var biome in new[] { 4, 7, -1 })
        {
            var p = WorldShopPlan.Get(biome, 5);
            Check(!p.Any && !p.Greece, "unknown biome " + biome + " stays unexpanded");
        }

        // Greece index is supplied by BiomeHolder, not hard-coded here.
        var shifted = WorldShopPlan.Get(7, 7);
        Check(shifted.Ninja && shifted.Berserker && shifted.Greece,
            "Greek detection follows supplied GreeceBiomeIndex");

        var shiftedToEgypt = WorldShopPlan.Get(6, 6);
        Check(shiftedToEgypt.Ninja && shiftedToEgypt.Berserker && shiftedToEgypt.Greece,
            "Supplied Greece index takes precedence over Egypt's static plan");

        var javelinWorlds = new (int Biome, int Greece)[]
        {
            (0, 5), (1, 5), (2, 5), (3, 5), (5, 5), (7, 7), (6, 6)
        };
        foreach (var (biome, greeceIndex) in javelinWorlds)
        {
            var p = WorldShopPlan.Get(biome, greeceIndex);
#if KTC_GAME_250 || (ANDROID && KTC_GAME_248)
            Check(p.Javelin && p.Any, $"Javelin enabled for biome {biome}, Greece={greeceIndex}");
#else
            Check(!p.Javelin, $"Javelin disabled for biome {biome}, Greece={greeceIndex}");
#endif
        }
        Check(!WorldShopPlan.Get(6, 5).Javelin, "Egypt keeps its native Javelin shop");
        foreach (int biome in new[] { 4, 7, -1 })
        {
            var p = WorldShopPlan.Get(biome, 5);
            Check(!p.Javelin && !p.Any, $"Unknown biome {biome} has no extended shop plan");
        }
        Check(new WorldShopPlan.Plan(false, false, false, javelin: true).Any,
            "A Javelin-only plan is not empty");

        Console.WriteLine($"RESULT: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }
}
