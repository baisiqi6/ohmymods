using KingdomEnhancedMod;
using UnityEngine;

namespace PerfHotpath;

public static class StartupCases
{
    public static void Run()
    {
        foreach (bool motionFails in new[] { false, true })
        {
            var calls = new List<string>();
            SamuraiChoreoMotion.Warm = () =>
            {
                calls.Add("motion");
                return motionFails ? throw new InvalidOperationException("motion registration failed") : true;
            };
            SamuraiDashVisuals.Warm = () =>
            {
                calls.Add("visuals");
                return motionFails ? true : throw new InvalidOperationException("visual registration failed");
            };
            HarmonyLib.Harmony.Patched = () => calls.Add("patches");
            new KingdomEnhancedPlugin().Load();
            Check.Equal("motion,visuals,patches", string.Join(",", calls), "independent warm-up and PatchAll");
        }

        Time.frameCount = 19;
        Check.Equal(19, OptionalQoLScope.CurrentFrameToken(), "plugin wires Unity frame token");
        int epoch = OptionalQoLScope.FrameCacheEpoch;
        Managers_OnLevelLoaded_MainBankerFixedDomain_Patch.OnLevelLoaded();
        Check.Equal(epoch + 1, OptionalQoLScope.FrameCacheEpoch, "plugin wires successful level load invalidation");
        OptionalQoLScope.FrameTokenProvider = null;
    }
}
