using KingdomEnhancedMod;

internal static class EgyptMapFixture
{
    // Mac KTC 2.4.7 resources.assets, Main_Map_Egypt (282x175). Paper-centered Unity Y-up.
    // Each box is the union of descendant Graphics. Terrain sizes come from Land Button rects.
    internal static readonly MountIslandFrame[] Graphics =
    {
        new MountIslandFrame(-77f, -87.2f, 1f, -31.1f),       // Ra
        new MountIslandFrame(12.1f, -87.7f, 109.1f, -28.31f), // Bata
        new MountIslandFrame(-141.2f, -52f, -46.2f, -3.04f),  // Sobek
        new MountIslandFrame(56.5f, -36.3f, 154.5f, 14.8f),   // Sphinx
        new MountIslandFrame(-125.1f, -0.6f, -19.1f, 85.61f), // Osiris
        new MountIslandFrame(-42.49f, -31.1f, 63.51f, 36.69f),// Anubis
        new MountIslandFrame(-32.4f, 30.2f, 73.6f, 92.8f)    // Final Island
    };

    internal static readonly MountIslandFrame[] Terrain =
    {
        new MountIslandFrame(-77f, -82.6f, 1f, -39.6f),
        new MountIslandFrame(12.1f, -84.7f, 109.1f, -41.7f),
        new MountIslandFrame(-141.2f, -50f, -46.2f, -7f),
        new MountIslandFrame(56.5f, -35.8f, 154.5f, 7.2f),
        new MountIslandFrame(-125.1f, -0.6f, -19.1f, 58.4f),
        new MountIslandFrame(-42.49f, -26.1f, 63.51f, 29.9f),
        new MountIslandFrame(-32.4f, 33.5f, 73.6f, 84.5f)
    };

    internal static readonly MountIslandFrame Union = new MountIslandFrame(-141.2f, -87.7f, 154.5f, 92.8f);
    internal const float MaxTerrainWidth = 106f;
}
