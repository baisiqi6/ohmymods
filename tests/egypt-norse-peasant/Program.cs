using System;
using KingdomEnhancedMod;
using UnityEngine;
using Policy = KingdomEnhancedMod.EgyptNorsePeasantPolicy;

internal static class Program
{
    private static int _checks;

    private static void Main()
    {
        AlternatesSuccessfulPromotionsPerHolder();
        BackfillsToFloorHalf();
        ExcludesNonIdleCandidates();
        SortsByPositionThenInstanceId();
        ScalesBothEnableHooksOnlyInEgypt();
        Console.WriteLine("egypt-norse-peasant: ALL PASS — " + _checks + " checks");
    }

    private static void AlternatesSuccessfulPromotionsPerHolder()
    {
        var sequence = new Policy.PromotionSequence();
        const int holder = 12;
        Check(sequence.NextUsesNorse(holder), "The first turn requests Norse");
        sequence.Complete(holder, expectedNorse: true, resultIsNorse: null);
        Check(sequence.NextUsesNorse(holder), "A missing result does not advance");
        sequence.Complete(holder, expectedNorse: true, resultIsNorse: false);
        Check(sequence.NextUsesNorse(holder), "An Egyptian fallback does not consume a Norse turn");

        for (int i = 0; i < 8; i++)
        {
            bool expectedNorse = i % 2 == 0;
            Check(sequence.NextUsesNorse(holder) == expectedNorse, "Successful turns alternate 1:1");
            sequence.Complete(holder, expectedNorse, expectedNorse);
        }

        sequence.Complete(holder, expectedNorse: true, resultIsNorse: true);
        sequence.Complete(holder, expectedNorse: false, resultIsNorse: true);
        Check(!sequence.NextUsesNorse(holder), "A mismatched Norse result does not consume an Egyptian turn");
        const int newHolder = 23;
        Check(sequence.NextUsesNorse(newHolder), "A new Holder starts with a Norse turn");
        sequence.Complete(holder, expectedNorse: true, resultIsNorse: true);
        Check(sequence.NextUsesNorse(newHolder), "Completion for the old Holder leaves the new Holder alone");
    }

    private static void BackfillsToFloorHalf()
    {
        var examples = new (int Norse, int Egypt, int Need)[]
        {
            (0, 0, 0), (0, 1, 0), (0, 2, 1), (0, 5, 2), (1, 3, 1), (1, 4, 1),
            (2, 2, 0), (2, 3, 0), (3, 2, 0), (4, 0, 0)
        };
        foreach (var (norse, egypt, expected) in examples)
        {
            int need = Policy.ComputeBackfillCount(norse, egypt);
            Check(need == expected, $"Expected {expected} replacements for {norse} Norse and {egypt} Egyptian");
            Check(Policy.ComputeBackfillCount(norse + need, egypt - need) == 0, "A second pass is idempotent");
        }
    }

    private static void ExcludesNonIdleCandidates()
    {
        bool Idle(bool enabled = true, bool inert = false, bool grabbed = false, bool stationary = false,
            bool stunned = false, bool target = false, bool petrified = false, bool embarked = false,
            bool boarding = false, bool purchasedCareer = false, int state = 0)
            => Policy.IsIdleCandidate(enabled, inert, grabbed, stationary, stunned, target, petrified,
                embarked, boarding, purchasedCareer, state);

        Check(Idle(), "A fresh peasant is eligible");
        Check(Idle(state: 1), "An idle peasant is eligible");
        Check(!Idle(enabled: false), "Disabled peasant");
        Check(!Idle(inert: true), "Inert peasant");
        Check(!Idle(grabbed: true), "Grabbed peasant");
        Check(!Idle(stationary: true), "Stationary peasant");
        Check(!Idle(stunned: true), "Stunned peasant");
        Check(!Idle(target: true), "Peasant targeting a tool");
        Check(!Idle(petrified: true), "Petrified peasant");
        Check(!Idle(embarked: true), "Embarked peasant");
        Check(!Idle(boarding: true), "Boarding peasant");
        Check(!Idle(purchasedCareer: true), "Peasant holding a purchased Hero career");
        Check(!Idle(state: 2), "Non-idle behavior state");
    }

    private static void SortsByPositionThenInstanceId()
    {
        var candidates = new (float X, int Id)[] { (2f, 3), (0f, 9), (2f, 1), (-1f, 4) };
        Array.Sort(candidates, (left, right) => Policy.CompareCandidates(left.X, left.Id, right.X, right.Id));
        Check(candidates[0].Id == 4 && candidates[1].Id == 9, "Sorts by increasing world X");
        Check(candidates[2].Id == 1 && candidates[3].Id == 3, "Equal X is ordered by instance ID");
    }

    private static void ScalesBothEnableHooksOnlyInEgypt()
    {
        var root = new GameObject("Peasant_norselands(Clone)");
        var peasant = root.AddComponent<Peasant>();
        var warrior = root.AddComponent<WarriorPeasant>();
        var mover = root.AddComponent<Mover>();
        root.transform.localScale = new Vector3(-1.25f, .9f, 1.4f);
        BiomeHolder.Inst.BiomeIndex = 6;
        Close(1.10f, Policy.EgyptNorseCivilianScaleY, "Egypt scale design value");
        Close(Policy.EgyptNorseCivilianScaleY, WarriorPeasant_OnEnable_Patch.EgyptWarriorPeasantScaleY,
            "OnEnable and runtime use the same scale");
        Peasant_OnEnable_Patch.Peasant_OnEnable_Postfix(peasant);
        Close(1.10f, root.transform.localScale.y, "Base Peasant.OnEnable applies Egypt scale");
        WarriorPeasant_OnEnable_Patch.WarriorPeasant_OnEnable_Postfix(warrior);
        Check(GreekScaleScope.TryGet(mover, out var y), "Both callbacks register the Egypt mover");
        Close(1.10f, y, "Mover registration is idempotent");
        Close(-1.25f, root.transform.localScale.x, "X facing and magnitude are preserved");
        Close(1.4f, root.transform.localScale.z, "Z is preserved");

        BiomeHolder.Inst.BiomeIndex = BiomeHolder.NorselandsBiomeIndex;
        GreekScaleScope.Tick();
        Check(!GreekScaleScope.TryGet(mover, out _), "The Egypt registration is inactive in Norse Lands");
        Close(.9f, root.transform.localScale.y, "Leaving Egypt restores the original Y");

        var freshRoot = new GameObject("Peasant_norselands");
        var freshWarrior = freshRoot.AddComponent<WarriorPeasant>();
        freshRoot.transform.localScale = new Vector3(1f, .95f, 1f);
        WarriorPeasant_OnEnable_Patch.WarriorPeasant_OnEnable_Postfix(freshWarrior);
        Close(.95f, freshRoot.transform.localScale.y, "Native Norse spawn does not receive Egypt Y");
    }

    private static void Close(float expected, float actual, string name)
        => Check(Math.Abs(expected - actual) < 0.0001f, name + $" (expected {expected}, got {actual})");

    private static void Check(bool passed, string name)
    {
        _checks++;
        if (!passed) throw new InvalidOperationException(name);
    }
}
