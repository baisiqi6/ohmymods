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
        Check.Call(mod, "RegisterCounterTroll", troll.GetInstanceID(), state);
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
        args[3] = new TargetCacher.SearchConditionDelegate { Pointer = new IntPtr(0x20000) };
        troll.GameObjectReads = troll.TypeReads = 0;
        for (int i = 0; i < 160; i++) Check.Call(hook, "Prefix", args);
        Check.Equal<object>(null, args[5], "unrelated condition never injects");
        Check.Reads("unrelated condition / counter troll gameObject", 0, troll.GameObjectReads);
        Check.Reads("unrelated condition / counter troll Type", 0, troll.TypeReads);
        args[3] = condition;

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
        var firstLease = args[5];
        Check.Call(hook, "Prefix", args);
        Check.Equal(false, ReferenceEquals(firstLease, args[5]), "postfix lease is not rentable before finalizer");
        Check.Call(hook, "Finalizer", null, args[5]);
        Check.Call(hook, "Finalizer", null, firstLease);
        Check.Equal(0, injected.Count, "returned lease clears the injected targets");
        Check.Equal<object>(null, noInjection, "out-of-range roster allocates no injection state");

        var other = Fixture.NewObject().AddComponent<Troll>();
        other.Type = EnemyType.TrollWeak;
        other.chargeRange = 5;
        other.TargetIgnoreSearchConditionDelegate = troll.TargetIgnoreSearchConditionDelegate;
        var otherState = Check.Call(mod, "GetTrollState", other);
        foreach (var flag in new[] { "Active", "HasDesignation", "Designated" }) Check.Set(otherState, flag, true);
        Check.Call(mod, "RegisterCounterTroll", other.GetInstanceID(), otherState);
        other.TargetPrioritySearchConditionDelegate = new() { Pointer = new IntPtr(0x30000) };
        args[3] = other.TargetPrioritySearchConditionDelegate;
        troll.GameObjectReads = troll.TypeReads = 0;
        Check.Call(hook, "Prefix", args);
        Check.Equal(true, args[5] != null, "a late-bound counter can inject on its first matching query");
        Check.Reads("late binding / already bound actor Type", 0, troll.TypeReads);
        Check.Reads("late binding / already bound actor gameObject", 0, troll.GameObjectReads);
        Check.Call(hook, "Finalizer", null, args[5]);

        other.TargetPrioritySearchConditionDelegate = troll.TargetPrioritySearchConditionDelegate;
        Check.Call(mod, "RegisterCounterTroll", other.GetInstanceID(), otherState);
        args[3] = condition;
        Check.Call(hook, "Prefix", args);
        Check.Equal<object>(null, args[5], "ambiguous delegate collision fails closed");
        Check.Call(mod, "RemoveCounterTroll", other.GetInstanceID());
        Check.Call(hook, "Prefix", args);
        Check.Equal(true, args[5] != null, "removing the collision leaves the surviving actor indexed");
        Check.Call(hook, "Finalizer", null, args[5]);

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
        Check.Equal(true, ReferenceEquals(firstLease, args[5]), "subsequent query rents the cleared lease");
        Check.Equal(failure, Check.Call(hook, "Finalizer", failure, args[5]), "query finalizer preserves the exception");
        Check.Equal<object>(null, args[5]!.GetType().GetField("Cache", Check.Instance)!.GetValue(args[5]),
            "query exception releases the lease");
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
