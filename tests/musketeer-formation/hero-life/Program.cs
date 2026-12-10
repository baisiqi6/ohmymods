using System;
using System.Collections.Generic;
using UnityEngine;

namespace KingdomEnhancedMod;

internal static class HeroFormationLifeTests
{
    private static int Main()
    {
        ArcherOptionsScope.IsActive = true;
        ModConfig.HeroArcherEnabled.Value = true;
        NetworkBigBoss.HasWorldAuth = true;
        Managers.Inst.world = new World { gameLayer = new Transform(new IntPtr(0x100)) };
        Time.time = 10f;
        Time.frameCount = 1;

        var left = NewHero(Archer.Side.Left);
        var right = NewHero(Archer.Side.Right);
        HeroArcherRuntime.Observe(left);
        HeroArcherRuntime.Observe(right);
        HeroArcherRuntime.Tick();

        var roster = new List<Archer>();
        Require(HeroArcherRuntime.CopyActiveHeroes(roster) == 2 && roster.Contains(left) && roster.Contains(right),
            "active roster returns one hero from each side");
        Require(HeroArcherRuntime.SideKeyOf(left) == -1 && HeroArcherRuntime.SideKeyOf(right) == 1,
            "formation side uses the hero seat");
        long initial = HeroArcherRuntime.FormationLife(left);
        Require(initial > 0 && HeroArcherRuntime.MatchesFormationLife(left, initial)
            && !HeroArcherRuntime.MatchesFormationLife(right, initial), "life tokens are positive and actor-specific");

        ModConfig.HeroArcherEnabled.Value = false;
        Require(HeroArcherRuntime.MatchesFormationLife(left, initial), "immediate toggle keeps the same-life proof");
        HeroArcherRuntime.Tick();
        Require(HeroArcherRuntime.CopyActiveHeroes(roster) == 0 && roster.Count == 0, "disabled runtime clears the roster");
        Require(HeroArcherRuntime.MatchesFormationLife(left, initial),
            "disabled Tick retains proof for a native leave still owed");
        Require(HeroArcherRuntime.CurrentActorLife(left) == 0, "disabled Tick clears the effects life");

        ModConfig.HeroArcherEnabled.Value = true;
        HeroArcherRuntime.Observe(left);
        HeroArcherRuntime.Tick();
        Require(HeroArcherRuntime.MatchesFormationLife(left, initial), "re-enabling keeps the same native life");

        HeroArcherRuntime.Clear();
        HeroArcherRuntime.Observe(left);
        HeroArcherRuntime.Tick();
        long reobserved = HeroArcherRuntime.FormationLife(left);
        Require(reobserved > initial && !HeroArcherRuntime.MatchesFormationLife(left, initial),
            "explicit clear never allows re-issuing a token");

        HeroArcherRuntime.OnEnable(left);
        long reused = HeroArcherRuntime.FormationLife(left);
        Require(reused > reobserved && !HeroArcherRuntime.MatchesFormationLife(left, reobserved),
            "pool reuse advances the token on the same pointer");

        left.Pointer = (IntPtr)0x12345;
        Require(!HeroArcherRuntime.MatchesFormationLife(left, reused), "pointer change invalidates the old token");
        HeroRecruitment.Grant(left);
        HeroArcherRuntime.Observe(left);
        Require(HeroArcherRuntime.FormationLife(left) > reused, "pointer replacement establishes a newer token");

        Console.WriteLine("passed=12 failed=0");
        return 0;
    }

    private static Archer NewHero(Archer.Side side)
    {
        var root = new GameObject("hero");
        var archer = new Archer();
        archer.Init(root, (IntPtr)(root.InstanceId * 16));
        archer.side = side;
        archer._embarkee._owner = archer;
        HeroRecruitment.Grant(archer);
        return archer;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
