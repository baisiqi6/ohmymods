namespace KingdomEnhancedMod;

internal readonly record struct BottomlessPurseState(bool Captured, int Debris1Layer,
    bool StockDebris1Ignore, int Debris2Layer, bool StockDebris2Ignore, bool Applied);

internal static class BottomlessPursePolicy
{
    internal static void Evaluate(in BottomlessPurseState current, bool modEnabled, bool featureEnabled,
        int debris1Layer, bool liveDebris1Ignore, int debris2Layer, bool liveDebris2Ignore,
        out BottomlessPurseState next, out bool writeDebris1, out bool targetDebris1Ignore,
        out bool writeDebris2, out bool targetDebris2Ignore)
    {
        next = current;
        writeDebris1 = writeDebris2 = targetDebris1Ignore = targetDebris2Ignore = false;
        if (modEnabled && featureEnabled)
        {
            if (debris1Layer < 0 && debris2Layer < 0) return;

            bool hadDebris1 = current.Captured && current.Debris1Layer >= 0;
            bool hadDebris2 = current.Captured && current.Debris2Layer >= 0;
            int d1 = hadDebris1 ? current.Debris1Layer : debris1Layer;
            int d2 = hadDebris2 ? current.Debris2Layer : debris2Layer;
            next = new BottomlessPurseState(true,
                d1, hadDebris1 ? current.StockDebris1Ignore : d1 >= 0 && liveDebris1Ignore,
                d2, hadDebris2 ? current.StockDebris2Ignore : d2 >= 0 && liveDebris2Ignore, true);
            writeDebris1 = d1 >= 0 && (!current.Applied || !liveDebris1Ignore);
            writeDebris2 = d2 >= 0 && (!current.Applied || !liveDebris2Ignore);
            targetDebris1Ignore = targetDebris2Ignore = true;
            return;
        }

        if (!current.Applied) return;
        targetDebris1Ignore = current.StockDebris1Ignore;
        targetDebris2Ignore = current.StockDebris2Ignore;
        writeDebris1 = current.Captured && current.Debris1Layer >= 0 && liveDebris1Ignore != targetDebris1Ignore;
        writeDebris2 = current.Captured && current.Debris2Layer >= 0 && liveDebris2Ignore != targetDebris2Ignore;
        next = current with { Applied = false };
    }
}
