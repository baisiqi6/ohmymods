using KingdomEnhancedMod;
using UnityEngine;
using Coatsink.Common;

namespace PerfHotpath;

public static class FollowCases
{
    public static void Run()
    {
        var world = Managers.Inst.world;
        var kRoot = new GameObject();
        kRoot.transform.parent = world.gameLayer;
        kRoot.transform.position.x = 97;
        var k = kRoot.AddComponent<Knight>();
        k._character = kRoot.AddComponent<Character>();
        k._damageable = kRoot.AddComponent<Damageable>();
        k._mover = kRoot.AddComponent<Mover>();
        var aRoot = new GameObject();
        aRoot.transform.parent = world.gameLayer;
        var a = aRoot.AddComponent<Archer>();
        a._character = aRoot.AddComponent<Character>();
        a._damageable = aRoot.AddComponent<Damageable>();
        a._mover = aRoot.AddComponent<Mover>();
        a._knight = k;
        Mover.Intercept = (Mover m, GameObject g, float s, ref float o, Mover.OffsetMode mode) =>
        { SquadFollowGuard.AdjustAnchor(m, g, s, ref o, mode); return true; };
        a._mover.SetGoal(kRoot, 1, 0, Mover.OffsetMode.Formation);
        Managers.Inst.kingdom.Right = 98;
        a.behaviour.CastCalls = a.FormationReads = k.FormationReads = 0;
        aRoot.transform.ChildChecks = kRoot.transform.ChildChecks = 0;
        for (int i = 0; i < 160; i++) SquadFollowGuard.BeforeMoverUpdate(a._mover);
        Check.Reads("160 follow leases on direct parent / IsChildOf", 0, aRoot.transform.ChildChecks + kRoot.transform.ChildChecks);
        int casts = a.behaviour.CastCalls, eligibility = a.FormationReads + k.FormationReads;
        var intermediate = new GameObject().transform;
        intermediate.parent = world.gameLayer;
        aRoot.transform.parent = intermediate;
        SquadFollowGuard.BeforeMoverUpdate(a._mover);
        Check.Reads("shared archer and mover under a nested parent / IsChildOf", 1, aRoot.transform.ChildChecks);
        Check.Equal(true, a._mover._goalOffset < -1f, "changed border visible immediately");
        float pausedOffset = a._mover._goalOffset;
        int formationsBeforePause = a.FormationReads + k.FormationReads;
        Time.timeScale = 0;
        Managers.Inst.kingdom.Right = 97;
        SquadFollowGuard.BeforeMoverUpdate(a._mover);
        SquadFollowGuard.Reconcile();
        Check.Equal(pausedOffset, a._mover._goalOffset, "pause preserves the written offset");
        Check.Equal(formationsBeforePause, a.FormationReads + k.FormationReads, "pause skips lease eligibility");
        Time.timeScale = 1;
        SquadFollowGuard.BeforeMoverUpdate(a._mover);
        Check.Equal(true, a._mover._goalOffset < pausedOffset, "resume updates the same lease");
        a.behaviour = new Haglet { latestGoto = 8 };
        SquadFollowGuard.BeforeMoverUpdate(a._mover);
        Check.Equal(0f, a._mover._goalOffset, "replacement Haglet invalidates the old follow lease");
        Check.Reads("160 follow leases / Cast<Haglet>", 0, casts);
        Check.Reads("160 follow leases / both GetFormation calls", 320, eligibility);
    }
}
