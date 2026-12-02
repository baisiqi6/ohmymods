using KingdomEnhancedMod;
using UnityEngine;

namespace PerfHotpath;

public static class CadenceCases
{
    public static void Run()
    {
        var layer = new GameObject("layer");
        var go = new GameObject();
        go.transform.parent = layer.transform;
        ArcherOptionsScope.Layer = layer.transform;
        var actor = go.AddComponent<Archer>();
        actor._character = go.AddComponent<Character>();
        actor._damageable = go.AddComponent<Damageable>();
        ModConfig.ArcherRateEnabled.Value = true;
        ModConfig.ArcherRateMultiplier.Value = 1.5f;
        for (int i = 0; i < 160; i++) PatchArcher_Options.OnArcherUpdateEnter(actor);
        int nonPositive = actor.GameObjectReads;
        actor.GameObjectReads = 0;
        for (int i = 0; i < 160; i++)
        {
            PatchArcher_Options.OnArcherUpdateExit(actor);
            PatchArcher_Options.OnArcherUpdateFailed(actor, null);
        }
        int empty = actor.GameObjectReads;
        actor._cooldown = 1f;
        ModConfig.ArcherRateMultiplier.Value = 1f;
        actor.GameObjectReads = 0;
        for (int i = 0; i < 160; i++) PatchArcher_Options.OnArcherUpdateEnter(actor);
        int unityRate = actor.GameObjectReads;
        ModConfig.ArcherRateMultiplier.Value = 1.5f;
        Time.deltaTime = .125f;
        PatchArcher_Options.OnArcherUpdateEnter(actor);
        actor._cooldown -= Time.deltaTime;
        PatchArcher_Options.OnArcherUpdateExit(actor);
        Check.Equal(.8125f, actor._cooldown, "eligible cooldown still folds native drain");
        PatchArcher_Options.OnArcherUpdateEnter(actor);
        PatchArcher_Options.OnArcherUpdateFailed(actor, new Exception("native fault"));
        actor._cooldown -= Time.deltaTime;
        PatchArcher_Options.OnArcherUpdateExit(actor);
        Check.Equal(.6875f, actor._cooldown, "failed native update discards the timer probe");
        Check.Reads("160 zero-cooldown prefixes / gameObject", 160, nonPositive);
        Check.Reads("160 unit-rate prefixes / gameObject", 160, unityRate);
        Check.Reads("empty cadence exits and finalizers / gameObject", 0, empty);
    }
}
