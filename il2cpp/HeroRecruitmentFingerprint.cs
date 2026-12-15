using System;
using System.Text;

namespace KingdomEnhancedMod;

// Saved object records are frozen by IslandSaveData.Save. The three live island clocks
// can advance before GlobalSaveData.SaveAsync serializes the containing global save.
// Exclude only those top-level clocks; retain every other property and complete object data.
internal static class HeroRecruitmentFingerprint
{
    internal const int Kind = 2;
    internal static string Hash(string json, string scope)
    {
        if (json == null) throw new ArgumentNullException(nameof(json));
        return CanonicalIslandJson.HashPrefixed(json, Encoding.UTF8.GetBytes("hero-island-objects-v2\n" + scope + "\n"));
    }

    internal static string HashProjectedLandZero(string json, string scope, int slot)
    {
        if (string.IsNullOrEmpty(json) || slot <= 0) return null;
        try
        {
            return CanonicalIslandJson.HashProjected(json,
                Encoding.UTF8.GetBytes("hero-island-objects-v2\n" + scope + "\n"), slot, true);
        }
        catch (Exception) { return null; }
    }
}
