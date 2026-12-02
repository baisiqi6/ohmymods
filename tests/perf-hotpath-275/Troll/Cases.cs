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
        Check.Call(hook, "Prefix", args);
        var injected = (IList)args[5]!.GetType().GetField("Injected", Check.Instance)!.GetValue(args[5])!;
        Check.Equal(1, injected.Count, "friendly target injected");
        Check.Call(hook, "Postfix", args[5]);
        Check.Equal(true, (bool)args[5]!.GetType().GetField("Restored", Check.Instance)!.GetValue(args[5])!,
            "postfix closes the temporary injection");
    }
}
