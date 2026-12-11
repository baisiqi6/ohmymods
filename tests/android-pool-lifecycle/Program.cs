using System;
using System.Reflection;
using KingdomEnhancedMod;

internal static class Program
{
    private static int _failures;
    private static int _checks;
    private static void Check(bool ok, string name)
    {
        _checks++;
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) _failures++;
    }
    private static void Hook(Type type, string method, params object[] args)
        => type.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, args);
    private static void Prefix() => Hook(typeof(AndroidProfessionPoolLifecycle), "InitPoolsPrefix");
    private static void Returned(PoolManager pm) => Hook(typeof(AndroidProfessionPoolLifecycle), "InitPoolsPostfix", pm);
    private static void Activated(PoolManager pm) => Hook(typeof(AndroidProfessionPoolActivation), "Postfix");
    private static PoolManager SetUp(bool active = true)
    {
        TestTotals.Reset();
        LogSource.ThrowOnInfo = false;
        ModConfig.Enabled.Value = true;
        Managers.Inst = new Managers { holder = new Holder() };
        Managers.Inst.holder.tagCharacterPairs.Add("Peasant", new object());
        Il2Cpp.BiomeHolder.Inst = new Il2Cpp.BiomeHolder { BiomeIndex = Il2Cpp.BiomeHolder.GreeceBiomeIndex };
        var pm = Managers.Inst.pools = new PoolManager((IntPtr)0x1000) { isActiveAndEnabled = active };
        Prefix();
        return pm;
    }
    private static void CheckWrites(int expected, string scenario)
    {
        var writes = TestTotals.WriterCalls;
        Check(TestTotals.Writes == expected * writes.Length, scenario + " total writes");
        foreach (var (writer, calls) in writes)
            Check(calls == expected, scenario + " — " + writer);
    }

    public static int Main()
    {
        var pm = SetUp();
        Activated(pm);
        CheckWrites(0, "activation cannot authorize without natural completion");
        Check(!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(pm), "initial writer is denied");

        pm = SetUp(active: false);
        Returned(pm);
        CheckWrites(0, "inactive completion creates no custom pools");
        Check(!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(pm), "inactive writer remains denied");
        pm.isActiveAndEnabled = true;
        Activated(pm);
        CheckWrites(1, "activation consumes completion recorded while inactive");

        pm = SetUp();
        Returned(pm);
        CheckWrites(1, "natural active completion reaches all pool writers");
        Check(AndroidProfessionPoolLifecycle.CanRegisterCustomPools(pm), "current initialized Unity PM is accepted");
        Prefix();
        // Simulates original throwing: Harmony does not call the postfix. The real
        // exception boundary is reviewed separately; the linked prefix must revoke.
        Activated(pm);
        CheckWrites(1, "outer activation cannot authorize after failed rebuild");
        Check(!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(pm), "failed rebuild retains no old receipt");
        Returned(pm);
        CheckWrites(2, "later successful rebuild can authorize again");

        pm = SetUp();
        Returned(pm);
        var otherUnityObjectSamePointer = new PoolManager(pm.Pointer);
        Managers.Inst.pools = otherUnityObjectSamePointer;
        Check(!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(otherUnityObjectSamePointer),
            "same pointer cannot transfer receipt to a different Unity instance");
        Check(!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(pm),
            "current global PM must match the initialized Unity instance");
        Activated(otherUnityObjectSamePointer);
        AndroidProfessionPoolLifecycle.RegisterPreparedPools(pm);
        CheckWrites(1, "neither the pointer replacement nor the noncurrent owner can write");
        var anotherWrapper = new PoolManager(pm.Pointer, pm.UnityId);
        Managers.Inst.pools = anotherWrapper;
        Check(AndroidProfessionPoolLifecycle.CanRegisterCustomPools(anotherWrapper),
            "equivalent Unity instance is accepted across managed wrappers");
        pm.Destroyed = true;
        Check(!AndroidProfessionPoolLifecycle.CanRegisterCustomPools(anotherWrapper),
            "destroyed receipt owner is rejected");
        Activated(anotherWrapper);
        CheckWrites(1, "a destroyed receipt owner cannot authorize any writer");

        pm = SetUp();
        var futureCurrent = new PoolManager((IntPtr)0x2000);
        Returned(futureCurrent);
        CheckWrites(0, "noncurrent native builder cannot write custom pools");
        Managers.Inst.pools = futureCurrent;
        Activated(futureCurrent);
        CheckWrites(1, "native builder fact survives until current ownership handoff");

        pm = SetUp();
        ModConfig.Enabled.Value = false;
        Returned(pm);
        CheckWrites(0, "disabled mod does not write custom pools");
        ModConfig.Enabled.Value = true;
        Activated(pm);
        CheckWrites(1, "mod enable consumes existing native completion");

        pm = SetUp();
        LogSource.ThrowOnInfo = true;
        Returned(pm);
        LogSource.ThrowOnInfo = false;
        Check(AndroidProfessionPoolLifecycle.CanRegisterCustomPools(pm),
            "diagnostic failure cannot revoke an original native success");

        CheckWrites(1, "diagnostic failure still reaches all pool writers");

        Console.WriteLine($"RESULT checks={_checks} failures={_failures}");
        return _failures == 0 ? 0 : 1;
    }
}

internal static class TestTotals
{
    public static (string Writer, int Calls)[] WriterCalls => new[]
    {
        (nameof(PatchRoles_NorseSquad), PatchRoles_NorseSquad.Calls),
        (nameof(PatchRoles_Crossbowman), PatchRoles_Crossbowman.Calls),
        (nameof(PatchEconomy_BankAssistants), PatchEconomy_BankAssistants.Calls),
        (nameof(CrossWorldMountDependencies), CrossWorldMountDependencies.Calls),
        (nameof(PatchRoles_Castle.ReRegisterModPools), PatchRoles_Castle.ReRegisterCalls),
        (nameof(PatchRoles_Castle.EnsurePoolForCharacter), PatchRoles_Castle.EnsureCharacterCalls),
        (nameof(WorkerPrefabPoolWarmup_Patch), WorkerPrefabPoolWarmup_Patch.Calls),
#if KTC_GAME_248 || KTC_GAME_250
        (nameof(PatchDivine_GhostSquads), PatchDivine_GhostSquads.Calls),
#endif
    };

    public static int Writes => WriterCalls.Sum(writer => writer.Calls);

    public static void Reset()
    {
        PatchRoles_NorseSquad.Calls = 0;
        PatchRoles_Crossbowman.Calls = 0;
        PatchEconomy_BankAssistants.Calls = 0;
        CrossWorldMountDependencies.Calls = 0;
        PatchRoles_Castle.ReRegisterCalls = 0;
        PatchRoles_Castle.EnsureCharacterCalls = 0;
        WorkerPrefabPoolWarmup_Patch.Calls = 0;
#if KTC_GAME_248 || KTC_GAME_250
        PatchDivine_GhostSquads.Calls = 0;
#endif
    }
}
