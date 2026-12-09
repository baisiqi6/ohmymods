using KingdomEnhancedMod;
using UnityEngine;

namespace PerfHotpath;

public static class ScaleCases
{
    public static void Run()
    {
        var unrelated = new GameObject().AddComponent<Mover>();
        for (int i = 0; i < 200; i++) GreekScaleScope.Maintain(unrelated);
        int unrelatedIds = unrelated.transform.IdCalls + unrelated.gameObject.IdCalls;
        var root = new GameObject();
        var mover = root.AddComponent<Mover>();
        GreekScaleScope.Register(mover, 1.2f);
        root.transform.IdCalls = 0;
        GreekScaleScope.Maintain(mover);
        Check.Reads("first registered Maintain / transform identity", 1, root.transform.IdCalls);
        root.transform.IdCalls = 0;
        GreekScaleScope.Maintain(mover);
        int maintainIds = root.transform.IdCalls;
        Check.Equal(1.2f, root.transform.localScale.y, "registered mover still scales");
        root.transform.IdCalls = mover.ComponentReads = 0;
        for (int i = 0; i < 200; i++) GreekScaleScope.MaintainRegisteredY();
        int steadyIds = root.transform.IdCalls, steadyEmbarkChecks = mover.ComponentReads;

        // Force a maintenance pass that really probes and finds no Embarkee.
        root.transform.localScale = new Vector3(-1f, 1f, 1f);
        GreekScaleScope.MaintainRegisteredY();
        Check.Equal(1.2f, root.transform.localScale.y, "repairs drift before the Embarkee exists");
        var embarkee = root.AddComponent<Embarkee>();
        embarkee.IsTargetingEmbarkable = true;
        root.transform.localScale = new Vector3(-1f, 1f, 1f);
        int before = root.transform.Writes;
        GreekScaleScope.MaintainRegisteredY();
        Check.Equal(before, root.transform.Writes, "a dynamically attached Embarkee prevents the write");
        mover.ComponentReads = 0;
        GreekScaleScope.MaintainRegisteredY();
        Check.Reads("valid cached Embarkee / repeated component lookup", 0, mover.ComponentReads);
        embarkee.IsTargetingEmbarkable = false;
        GreekScaleScope.MaintainRegisteredY();
        Check.Equal(1.2f, root.transform.localScale.y, "cached component still checks current embarkation state");

        ModConfig.Enabled.Value = false;
        GreekScaleScope.Maintain(mover);
        Check.Equal(1f, root.transform.localScale.y, "same-frame disable restores an otherwise unchanged Y receipt");
        ModConfig.Enabled.Value = true;
        GreekScaleScope.Maintain(mover);
        Check.Equal(1.2f, root.transform.localScale.y, "same-frame re-enable reapplies Y");
        BiomeHolder.Inst.BiomeIndex = 0;
        GreekScaleScope.Maintain(mover);
        Check.Equal(1f, root.transform.localScale.y, "same-frame biome change restores Y");
        BiomeHolder.Inst.BiomeIndex = BiomeHolder.GreeceBiomeIndex;
        GreekScaleScope.Unregister(mover);
        Check.Equal(false, GreekScaleScope.TryGet(mover, out _), "unregister removes mover lookup");
        Check.Reads("200 unrelated movers / identity getters", 0, unrelatedIds);
        Check.Reads("steady registered Maintain / transform identity", 0, maintainIds);
        Check.Reads("200 stable LateUpdates / transform identity", 0, steadyIds);
        Check.Reads("200 stable LateUpdates / GetComponent<Embarkee>", 0, steadyEmbarkChecks);
    }
}
