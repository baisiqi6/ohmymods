using System;
using System.Reflection;
using HarmonyLib;
using KingdomEnhancedMod;

int passed = 0;
int failed = 0;

VerifyDrops("one gem", 1, 5);
VerifyDrops("two gems", 2, 6);
VerifyDrops("three gems", 3, 7);
VerifyDrops("one gem with bonus 1", 1, 2, bonus: 1);
VerifyDrops("one gem with 1.49 multiplier and bonus 1 (negative postfix delta)", 1, 2, multiplier: 1.49f, bonus: 1);
VerifyDrops("1.5 income multiplier", 2, 7, multiplier: 1.5f);
VerifyDrops("0.5 income multiplier", 2, 5, multiplier: 0.5f);
VerifyDrops("zero bonus", 2, 2, bonus: 0);
VerifyDrops("negative bonus", 2, 2, bonus: -3);
VerifyDrops("bonus above maximum", 2, 12, bonus: 99);
VerifyDrops("mod disabled", 2, 2, enabled: false);
VerifyDrops("coin chest", 12, 12, currency: CurrencyType.Coins);
VerifyDrops("Mount Island chest", 7, 7, name: "KEM.MountIslandGems.v1/guid/11/1/0");
VerifyDrops("Per-island Heavy Shield chest", 4, 4, name: "KEM.PerIslandModGems.v1/123456789abcdef0123456789abcdef0/0/shield/1/0");
VerifyDrops("Per-island Berserker Hermit chest", 3, 3, name: "KEM.PerIslandModGems.v1/123456789abcdef0123456789abcdef0/0/berserker/1/0");
VerifyDrops("non-authority client", 2, 2, hasWorldAuth: false);
VerifyDrops("empty chest", 0, 0);
VerifyDrops("zero income multiplier", 2, 0, multiplier: 0f);
VerifyDrops("income rounded to zero still grants bonus 4", 1, 4, multiplier: 0.5f);
VerifyDrops("income rounded to zero with bonus 1", 1, 1, multiplier: 0.5f, bonus: 1);
VerifyDrops("tiny positive multiplier 2^-15", 32768, 5, multiplier: 1f / 32768f);
Run("skipped original restores amount for both 2-gem and 1-gem chests", VerifySkippedOriginal);
Run("native exception on 1-gem chest restores currencyAmount and rethrows", VerifyNativeExceptionRestoresAmount);
Run("Harmony binding", VerifyHarmonyContract);
Console.WriteLine($"RESULT {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

void VerifyDrops(string scenario, int amount, int expectedDrops, float multiplier = 1f,
    int bonus = 4, bool enabled = true, CurrencyType currency = CurrencyType.Gems,
    string name = "Native chest", bool hasWorldAuth = true) => Run(scenario, () =>
{
    ModConfig.Enabled.Value = enabled;
    ModConfig.NativeGemChestBonus.Value = bonus;
    NetworkBigBoss.HasWorldAuth = hasWorldAuth;
    Managers.Inst = new Managers { game = new Game { currentLevelConfig = new LevelConfig { incomeMultiplier = multiplier } } };
    var chest = new Chest { currencyType = currency, currencyAmount = amount };
    chest.gameObject.name = name;
    var spill = new Chest._SpillCurrency_d__26 { __4__this = chest };

    Check(spill.MoveNext() && spill.__1__state == 1 && spill.WaitSeconds == chest.activateSpawnWaitTime,
        "state 0 should yield the activation wait");
    Check(chest.currencyAmount == amount && chest.KeepPersisting == null && spill.DropCount == 0,
        "state 0 should leave the unopened chest intact");

    Check(spill.MoveNext(), "state 1 should yield");
    Check(chest.currencyAmount == 0 && chest.KeepPersisting == false,
        "native state 1 should zero the amount and stop persisting the chest");

    for (int dropped = 1; spill.__1__state == 2; dropped++)
    {
        Check(dropped < expectedDrops && spill.DropCount == dropped && !spill.APEmpty
            && spill.WaitSeconds == chest.spawnWaitTime, $"expected active drop loop after drop {dropped}");
        Check(spill._numToDrop_5__2 == expectedDrops - dropped,
            $"expected {expectedDrops - dropped} drops remaining after drop {dropped}, got {spill._numToDrop_5__2}");
        Check(spill.MoveNext(), "state 2 should yield the next drop or the fade");
    }

    Check(spill.__1__state == 3 && spill.APEmpty && spill.WaitSeconds == 10f,
        "the exhausted loop should yield the empty chest fade");
    Check(spill._numToDrop_5__2 == -1, "final empty check should decrement the counter to -1");
    Check(!spill.MoveNext() && spill.__1__state == -1, "the fade should end the iterator");
    Check(spill.DropCount == expectedDrops, $"expected {expectedDrops} total drops, got {spill.DropCount}");
});

static void VerifySkippedOriginal()
{
    ModConfig.Enabled.Value = true;
    ModConfig.NativeGemChestBonus.Value = 4;
    NetworkBigBoss.HasWorldAuth = true;
    Managers.Inst = new Managers { game = new Game { currentLevelConfig = new LevelConfig { incomeMultiplier = 1f } } };

    foreach (int amount in new[] { 2, 1 })
    {
        var chest = new Chest { currencyAmount = amount, currencyType = CurrencyType.Gems };
        var spill = new Chest._SpillCurrency_d__26 { __4__this = chest, __1__state = 1 };
        Check(!spill.MoveNext(false) && spill.__1__state == 1 && spill._numToDrop_5__2 == 0
            && spill.DropCount == 0 && chest.currencyAmount == amount && chest.KeepPersisting == null,
            $"skipping state 1 on {amount}-gem chest should leave the chest and counter intact");
    }

    var spill2 = new Chest._SpillCurrency_d__26 { __4__this = new Chest { currencyAmount = 2, currencyType = CurrencyType.Gems }, __1__state = 2 };
    PatchEconomy_GemChestBonus.Postfix(spill2, false, new PatchEconomy_GemChestBonus.SpillBonusState { PostfixDelta = 4 });
    Check(spill2._numToDrop_5__2 == 0, "postfix must honor __runOriginal even with an active loop");
}

static void VerifyNativeExceptionRestoresAmount()
{
    ModConfig.Enabled.Value = true;
    ModConfig.NativeGemChestBonus.Value = 4;
    NetworkBigBoss.HasWorldAuth = true;
    Managers.Inst = new Managers { game = new Game { currentLevelConfig = new LevelConfig { incomeMultiplier = 1f } } };
    var chest = new Chest { currencyAmount = 1, currencyType = CurrencyType.Gems };
    var spill = new Chest._SpillCurrency_d__26 { __4__this = chest, __1__state = 1, ThrowOnState1BeforeConsume = true };

    bool threw = false;
    try { spill.MoveNext(true); }
    catch (InvalidOperationException) { threw = true; }
    Check(threw, "native exception must be rethrown");
    Check(chest.currencyAmount == 1, $"expected restored currencyAmount=1, got {chest.currencyAmount}");
}

static void VerifyHarmonyContract()
{
    const BindingFlags methods = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    Type patchType = typeof(PatchEconomy_GemChestBonus);
    var attribute = patchType.GetCustomAttribute<HarmonyPatch>();
    Check(attribute?.DeclaringType == typeof(Chest._SpillCurrency_d__26) && attribute.MethodName == "MoveNext",
        "HarmonyPatch should target Chest._SpillCurrency_d__26.MoveNext");
    var prefix = patchType.GetMethod("Prefix", methods);
    var postfix = patchType.GetMethod("Postfix", methods);
    var finalizer = patchType.GetMethod("Finalizer", methods);
    Check(prefix?.GetCustomAttribute<HarmonyPrefix>() != null
        && postfix?.GetCustomAttribute<HarmonyPostfix>() != null
        && finalizer?.GetCustomAttribute<HarmonyFinalizer>() != null,
        "Harmony prefix, postfix, and finalizer attributes should be present");
}

void Run(string scenario, Action test)
{
    try
    {
        test();
        passed++;
        Console.WriteLine($"PASS {scenario}");
    }
    catch (InvalidOperationException e)
    {
        failed++;
        Console.WriteLine($"FAIL {scenario}: {e.Message}");
    }
}

static void Check(bool condition, string detail)
{
    if (!condition) throw new InvalidOperationException(detail);
}
