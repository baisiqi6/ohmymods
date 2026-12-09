using System.Collections;
using KingdomEnhancedMod;
using UnityEngine;

namespace PerfHotpath;

public static class RuntimeCases
{
    private static Archer ArcherOn(GameObject go)
    {
        var a = new Archer();
        a.Init(go, new IntPtr(go.InstanceId * 16));
        a.side = Archer.Side.Left;
        return a;
    }

    public static void Run()
    {
        ModConfig.HeroArcherEnabled.Value = true;
        for (int i = 0; i < 520; i++) HeroArcherRuntime.OnEnable(ArcherOn(new GameObject()));
        var go = new GameObject();
        var actor = ArcherOn(go);
        go.IdReads = 0;
        for (int i = 0; i < 160; i++) HeroArcherRuntime.Observe(actor);
        int unpaidReads = go.IdReads;
        HeroRecruitment.Grant(actor);
        HeroArcherRuntime.Observe(actor);
        Check.Equal(1, HeroArcherRuntime.CurrentActorLife(actor), "520 ordinary spawns leave room for purchased life");
        HeroArcherRuntime.OnEnable(actor);
        Check.Equal(2, HeroArcherRuntime.CurrentActorLife(actor), "tracked enable still retires previous life");
        HeroArcherRuntime.Clear();
        Check.Equal(0, HeroArcherRuntime.CurrentActorLife(actor), "clear retires life");
        HeroRecruitment.Revoke(actor);
        go.IdReads = 0;
        HeroArcherRuntime.Observe(actor);
        Check.Reads("cleared actor no longer hits the pointer index / GetInstanceID", 0, go.IdReads);
        var actors = (IDictionary)typeof(HeroArcherRuntime).GetField("_actors", Check.Static)!.GetValue(null)!;
        Check.Equal(0, actors.Count, "clear retires actors");
        Check.Reads("160 unpaid observations / GetInstanceID", 0, unpaidReads);
    }
}
