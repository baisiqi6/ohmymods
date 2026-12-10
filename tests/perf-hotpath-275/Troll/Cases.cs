using System.Collections;
using FriendlyTrollFriendlyFireTests;
using KingdomEnhancedMod;

namespace PerfHotpath;

public static class TrollCases
{
    public static void Run()
    {
        Fixture.Reset();
        var mod = typeof(PatchDivine_FriendlyTroll);
        var troll = Fixture.NewObject().AddComponent<Troll>();
        troll.Type = EnemyType.TrollWeak;
        troll.chargeRange = 5;
        troll.TargetPrioritySearchConditionDelegate = new();
        troll.TargetIgnoreSearchConditionDelegate = new();
        var state = Check.Call(mod, "GetTrollState", troll);
        foreach (var flag in new[] { "Active", "HasDesignation", "Designated" }) Check.Set(state, flag, true);
        ((IDictionary)mod.GetField("ActiveCounterTrolls", Check.Static)!.GetValue(null)!).Add(troll.GetInstanceID(), state);
        var hook = Check.Nested(mod, "PriorityTargetPatch");
        var args = new object[] { new TargetCacher(), 0f, 5f,
            troll.TargetPrioritySearchConditionDelegate, troll.TargetIgnoreSearchConditionDelegate, null };
        troll.GameObjectReads = 0;
        for (int i = 0; i < 160; i++) Check.Call(hook, "Prefix", args);
        Check.Reads("empty friendly roster / counter troll gameObject", 0, troll.GameObjectReads);
        Check.Equal<object>(null, args[5], "no temporary injection");
        var friendly = Fixture.Friendly(invulnerable: false);
        Production.RegisterFriendly(friendly.Troll);
        var condition = args[3];
        var ignore = args[4];
        troll.GameObjectReads = 0;
        int authReads = NetworkBigBoss.HasWorldAuthReads;
        args[3] = null;
        Check.Call(hook, "Prefix", args);
        Check.Equal<object>(null, args[5], "ordinary priority query without condition cannot impersonate a counter charge");
        args[3] = condition;
        args[4] = null;
        Check.Call(hook, "Prefix", args);
        Check.Equal<object>(null, args[5], "ordinary priority query without ignore cannot impersonate a counter charge");
        Check.Equal(authReads, NetworkBigBoss.HasWorldAuthReads, "null-delegate query exits before reading authority");
        Check.Reads("null-delegate query / counter troll gameObject", 0, troll.GameObjectReads);
        args[4] = ignore;
        friendly.Troll.transform.position = new UnityEngine.Vector3(7, 0, 0);
        Check.Call(hook, "Prefix", args);
        var noInjection = args[5];
        friendly.Troll.transform.position = new UnityEngine.Vector3(0, 0, 0);
        Check.Call(hook, "Prefix", args);
        var injected = (IList)args[5]!.GetType().GetField("Injected", Check.Instance)!.GetValue(args[5])!;
        Check.Equal(1, injected.Count, "friendly target injected");
        Check.Call(hook, "Postfix", args[5]);
        Check.Equal(true, (bool)args[5]!.GetType().GetField("Restored", Check.Instance)!.GetValue(args[5])!,
            "postfix closes the temporary injection");
        Check.Equal<object>(null, noInjection, "out-of-range roster allocates no injection state");

        var callerHook = Check.Nested(mod, "ChargeCallerPatch");
        var nested = Fixture.NewObject().AddComponent<Troll>();
        nested.Type = EnemyType.TrollWeak;
        nested.chargeRange = troll.chargeRange;
        nested.TargetPrioritySearchConditionDelegate = troll.TargetPrioritySearchConditionDelegate;
        nested.TargetIgnoreSearchConditionDelegate = troll.TargetIgnoreSearchConditionDelegate;

        var outer = new object[] { troll, 0 };
        Check.Call(callerHook, "Prefix", outer);
        var inner = new object[] { nested, 0 };
        Check.Call(callerHook, "Prefix", inner);
        troll.GameObjectReads = 0;
        Check.Call(hook, "Prefix", args);
        Check.Equal<object>(null, args[5], "known but untracked nested caller must not fall back to matching outer troll");
        Check.Reads("untracked nested caller / outer troll gameObject", 0, troll.GameObjectReads);
        var failure = new InvalidOperationException("native nested search fault");
        Check.Equal(failure, Check.Call(callerHook, "Finalizer", failure, inner[1]), "search finalizer preserves the exception");

        args[2] = 4f;
        Check.Call(hook, "Prefix", args);
        Check.Equal<object>(null, args[5], "tracked caller still respects range identity");
        args[2] = 5f;
        Check.Call(hook, "Prefix", args);
        Check.Equal(true, args[5] != null, "nested unwind restores the outer caller");
        Check.Equal(failure, Check.Call(hook, "Finalizer", failure, args[5]), "query finalizer preserves the exception");
        Check.Equal(true, (bool)args[5]!.GetType().GetField("Restored", Check.Instance)!.GetValue(args[5])!,
            "query exception closes the temporary injection");
        Check.Call(callerHook, "Finalizer", null, outer[1]);

        friendly.Troll.transform.position = new UnityEngine.Vector3(700, 0, 0);
        friendly.Damageable.isDead = true;
        var reuse = (IList)mod.GetField("StaleFriendlyIds", Check.Static)!.GetValue(null)!;
        var inUse = mod.GetField("_staleFriendlyIdsInUse", Check.Static)!;
        reuse.Add(int.MinValue);
        inUse.SetValue(null, true); // Simulate an outer query holding the reusable list.
        try
        {
            Check.Call(hook, "Prefix", args);
            Check.Equal<object>(null, args[5], "stale-only roster allocates no injection state");
            Check.Equal(0, ((IDictionary)mod.GetField("ActiveFriendlies", Check.Static)!.GetValue(null)!).Count,
                "dead friendly pruned even outside the query range");
            Check.Equal(1, reuse.Count, "nested scratch cleanup cannot consume the outer list");
        }
        finally
        {
            reuse.Clear();
            inUse.SetValue(null, false);
        }
    }
}
