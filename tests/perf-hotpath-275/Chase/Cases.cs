using KingdomEnhancedMod;
using UnityEngine;

namespace PerfHotpath;

public static class ChaseCases
{
    public static void Run()
    {
        var root = Managers.Inst.world.gameLayer;
        var go = new GameObject();
        go.transform.parent = root;
        var b = go.AddComponent<Berserker>();
        var targets = new TargetArray(new GameObject());
        var scanner = new Scanner { Observer = go.transform, _filtered = targets, NativeCount = 1 };
        Time.ScaleReads = 0;
        PatchCombatChaseGuard.Filter(scanner);
        Check.Reads("empty scanner roster / timeScale", 0, Time.ScaleReads);
        b.enemyScanner = scanner;
        PatchCombatChaseGuard.TickBerserker(b, false);
        Time.ScaleReads = 0;
        PatchCombatChaseGuard.Filter(new Scanner());
        PatchCombatChaseGuard.Filter(new Scanner { Pointer = scanner.Pointer, Destroyed = true });
        Check.Reads("untracked or destroyed scanners / timeScale", 0, Time.ScaleReads);
        scanner.NativeCount = 0;
        Managers.Reads = Time.ScaleReads = 0;
        PatchCombatChaseGuard.Filter(scanner);
        Check.Reads("registered empty scanner / Context", 0, Managers.Reads);
        Check.Reads("registered empty scanner / timeScale", 0, Time.ScaleReads);
        scanner.NativeCount = 1;
        scanner.ObserverReads = 0;
        for (int i = 0; i < 160; i++) PatchCombatChaseGuard.TickBerserker(b, false);
        int bindReads = scanner.ObserverReads;

        Managers.Reads = 0;
        for (int i = 0; i < 160; i++) PatchCombatChaseGuard.Filter(scanner);
        int contextReads = Managers.Reads, steadyWrites = targets.Writes + scanner.CountWrites;
        int nightReads = targets.Reads;
        Time.timeScale = 0;
        scanner.NativeCount = 3;
        Managers.Reads = 0;
        PatchCombatChaseGuard.Filter(scanner);
        Check.Equal(3, scanner.NativeCount, "pause leaves the scanner unchanged");
        Check.Reads("paused registered scanner / Context", 0, Managers.Reads);
        Time.timeScale = 1;
        targets.Reads = 0;
        PatchCombatChaseGuard.Filter(scanner); // No Ensure between pause and resume.
        Check.Equal(1, scanner.NativeCount, "resumed scanner remains bound and truncates overflow");
        Check.Equal(1, scanner.CountWrites, "overflow still writes count even with no predicate removals");
        Check.Reads("night overflow / only the compaction pass reads the array", 1, targets.Reads);
        scanner.NativeCount = -1;
        PatchCombatChaseGuard.Filter(scanner);
        Check.Equal(0, scanner.NativeCount, "negative native count is still truncated");

        var replacement = new Scanner { _filtered = targets, NativeCount = 3 };
        b.enemyScanner = replacement;
        PatchCombatChaseGuard.TickBerserker(b, false);
        scanner.NativeCount = 3;
        PatchCombatChaseGuard.Filter(scanner);
        Check.Equal(3, scanner.NativeCount, "retired scanner no longer receives writes");
        replacement.Observer = go.transform;
        PatchCombatChaseGuard.TickBerserker(b, false);
        PatchCombatChaseGuard.Filter(replacement);
        Check.Equal(1, replacement.NativeCount, "binding retries after native observer initialization");

        var retreating = new GameObject();
        retreating.transform.parent = root;
        retreating.AddComponent<Enemy>().shouldRetreat = true;
        Managers.Inst.kingdom.isDaytime = true;
        var survivor = new GameObject();
        replacement._filtered = new TargetArray(retreating, survivor);
        replacement.NativeCount = 2;
        PatchCombatChaseGuard.Filter(replacement);
        Check.Equal(1, replacement.NativeCount, "dawn retreat still filters");
        Check.Equal(survivor, replacement._filtered[0], "survivor compacts into first slot");
        Check.Equal<GameObject>(null, replacement._filtered[1], "native tail cleared after removal");
        Managers.Inst.kingdom.isDaytime = false;
        b.fsm.Current = (int)Berserker.State.Attack;
        go.transform.position = new Vector3(80);
        replacement._filtered = new TargetArray(survivor);
        replacement.NativeCount = 1;
        PatchCombatChaseGuard.Filter(replacement);
        Check.Equal(0, replacement.NativeCount, "night fast path must not preserve targets during a berserker return");
        Check.Equal<GameObject>(null, replacement._filtered[0], "returning berserker clears the target");

        Check.Reads("160 stable night queries / target array reads", 0, nightReads);
        Check.Reads("160 unchanged scanner passes / Context", 160, contextReads);
        Check.Reads("160 unchanged scanner passes / writes", 0, steadyWrites);
        Check.Reads("160 stable Ensure calls / scanner.observer", 0, bindReads);
    }
}
