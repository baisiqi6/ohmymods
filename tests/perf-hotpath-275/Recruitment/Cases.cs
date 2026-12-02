using System.Collections;
using KingdomEnhancedMod;
using UnityEngine;

namespace PerfHotpath;

public static class RecruitmentCases
{
    public static void Run()
    {
        var type = typeof(HeroRecruitment);
        var state = Activator.CreateInstance(Check.Nested(type, "IslandState"), true)!;
        var seats = (IList)state.GetType().GetField("Seats", Check.Instance)!.GetValue(state)!;
        var seatType = Check.Nested(type, "Seat");
        Check.Set(state, "Ready", true);
        Check.Set(state, "World", Check.Call(type, "WorldKey"));
        type.GetField("_current", Check.Static)!.SetValue(null, state);
        var go = new GameObject();
        var archer = go.Add(new Archer());
        var damage = go.Add(new Damageable());
        var character = go.Add(new Character { _damageable = damage });
        for (int i = 0; i < 160; i++) HeroArcherTowerPolicy.Observe(archer);
        Check.Reads("160 observations without purchased seats / GetInstanceID", 0, go.IdReads);
        HeroRecruitment.Observe(archer);
        archer.ComponentReads = 0;
        Time.time += .25f;
        for (int i = 0; i < 160; i++) HeroRecruitment.Observe(archer);
        int steady = archer.ComponentReads;
        archer.ComponentReads = 0;
        Time.time += .25f;
        HeroRecruitment.Observe(archer);
        Check.Reads("candidate refresh at 0.5s / GetComponent<Character>", 1, archer.ComponentReads);
        var roster = (IDictionary)type.GetField("Candidates", Check.Static)!.GetValue(null)!;
        seats.Add(Activator.CreateInstance(seatType, true));
        var purchased = Activator.CreateInstance(seatType, true)!;
        Check.Set(purchased, "Owner", roster[character.Pointer]);
        Check.Set(purchased, "Damage", damage);
        seats.Add(purchased);
        Check.Equal(true, HeroArcherTowerPolicy.IsProtected(archer), "second purchased seat survives unbound first seat");
        Check.Equal(false, HeroArcherTowerPolicy.AllowSlot(archer, new GuardSlot()), "second seat still refuses towers");
        archer._guardSlot = new GuardSlot { archer = archer };
        HeroArcherTowerPolicy.Observe(archer);
        Check.Equal(1, archer.ExitCount, "purchased archer routed through native exit");
        go.Current = false;
        Check.Equal(false, HeroRecruitment.IsPurchased(archer), "cached pointer cannot bypass scope");
        HeroArcherTowerPolicy.Observe(archer); // Clear the pending release while this actor is unprotected.
        go.Current = true;
        HeroArcherTowerPolicy.Observe(archer);
        Check.Equal(2, archer.ExitCount, "re-entering scope does not inherit release cooldown");
        Time.time -= 2f;
        archer.ComponentReads = 0;
        HeroRecruitment.Observe(archer);
        Check.Reads("clock rollback / GetComponent<Character>", 1, archer.ComponentReads);
        Check.Reads("160 recent observations / GetComponent<Character>", 0, steady);

        var recycledRoot = new GameObject();
        var recycled = recycledRoot.Add(new Archer { Pointer = archer.Pointer });
        var recycledCharacter = recycledRoot.Add(new Character { _damageable = recycledRoot.Add(new Damageable()) });
        HeroRecruitment.OnEnable(recycled);
        HeroRecruitment.Observe(recycled);
        Check.Equal(true, roster.Contains(recycledCharacter.Pointer), "same actor address with a new Character observes immediately");
        Check.Equal(false, HeroRecruitment.IsPurchased(recycled), "a recycled address never inherits a purchased seat");
        var byArcher = (IDictionary)type.GetField("CandidatesByArcher", Check.Static)!.GetValue(null)!;
        var byRoot = (IDictionary)type.GetField("CandidatesByRoot", Check.Static)!.GetValue(null)!;
        long beforeLife = (long)roster[recycledCharacter.Pointer]!.GetType().GetField("Life", Check.Instance)!.GetValue(roster[recycledCharacter.Pointer])!;
        var despawnPatch = Check.Nested(type, "DespawnPatch");
        var beforeMethod = despawnPatch.GetMethod("Before", Check.Static)!;
        var afterMethod = despawnPatch.GetMethod("After", Check.Static)!;
        var delayedArgs = new object[] { recycledRoot, 1f, null };
        beforeMethod.Invoke(null, delayedArgs);
        afterMethod.Invoke(null, new[] { delayedArgs[2] });
        Check.Equal(true, roster.Contains(recycledCharacter.Pointer), "delayed FastDespawn keeps observed candidate");
        var despawnArgs = new object[] { recycledRoot, 0f, null };
        beforeMethod.Invoke(null, despawnArgs);
        recycledRoot.activeInHierarchy = false;
        afterMethod.Invoke(null, new[] { despawnArgs[2] });
        Check.Equal(false, roster.Contains(recycledCharacter.Pointer), "production DespawnPatch retires observed candidate");
        Check.Equal(false, byArcher.Contains(recycled.Pointer), "production DespawnPatch clears CandidatesByArcher");
        Check.Equal(false, byRoot.Contains(recycledRoot.Pointer), "production DespawnPatch clears CandidatesByRoot");
        recycledRoot.activeInHierarchy = true;
        HeroRecruitment.OnEnable(recycled);
        HeroRecruitment.Observe(recycled);
        Check.Equal(true, roster.Contains(recycledCharacter.Pointer), "re-observation is not suppressed by the despawned candidate");
        // This root never belonged to hero recruitment. The shared existing native hook still
        // reports a completed immediate recycle and ignores a delayed or unsuccessful request.
        var unrelated = new GameObject();
        var notifications = new List<GameObject>();
        HeroRecruitment.DespawnPatch.OnImmediatePoolDespawn = notifications.Add;
        try
        {
            void FastDespawn(float delay, bool deactivated)
            {
                unrelated.activeInHierarchy = true;
                var args = new object[] { unrelated, delay, null };
                beforeMethod.Invoke(null, args);
                unrelated.activeInHierarchy = !deactivated;
                afterMethod.Invoke(null, new[] { args[2] });
            }

            FastDespawn(1f, true);
            FastDespawn(0f, false);
            Check.Equal(0, notifications.Count, "delayed or active root cannot notify pool registry");
            FastDespawn(0f, true);
            Check.Equal(unrelated, notifications.Single(), "immediate despawn observed before hero ownership gate");
        }
        finally { HeroRecruitment.DespawnPatch.OnImmediatePoolDespawn = null; }
        long afterLife = (long)roster[recycledCharacter.Pointer]!.GetType().GetField("Life", Check.Instance)!.GetValue(roster[recycledCharacter.Pointer])!;
        Check.Equal(true, afterLife > beforeLife, "re-observed pooled actor receives a fresh Life");
    }
}
