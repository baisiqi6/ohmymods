// Mod-side inputs used by the source-linked Android banner adapter.
namespace KingdomEnhancedMod
{
    internal static class HeavyShieldIdentity
    {
        internal sealed class Session { internal int Land; internal long World; }

        internal static Session Current { get; set; }
        internal static HeavyShieldCampaignToken? Campaign { get; set; }
        internal static bool ValidateCampaign(in HeavyShieldCampaignToken token) => Campaign == token;
        internal static bool TryGetCampaign(out HeavyShieldCampaignToken token)
        {
            token = Campaign.GetValueOrDefault();
            return Campaign.HasValue;
        }
    }

    internal static class HeavyShieldRuntime
    {
        internal static bool Enabled { get; set; } = true;
    }

    internal static class PatchMusketeerFormation
    {
        internal static Formation DirectedTransaction;
        internal static bool HasActiveDirectedTransaction(Formation formation) => DirectedTransaction == formation;
    }

    internal static class PatchWorld_FleetBoatFormation
    {
        internal static Formation DirtyRows;
        internal static bool HasDirtyRowTypes(Formation formation) => DirtyRows == formation;
    }

    internal class KingdomEnhancedPlugin
    {
        internal static KingdomEnhancedPlugin Instance = new();
        internal Logger LogSource = new();
        internal class Logger
        {
            internal int Calls;
            internal void LogWarning(string message) => Calls++;
        }
    }
}
