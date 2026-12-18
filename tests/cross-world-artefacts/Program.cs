using Policy = KingdomEnhancedMod.CrossWorldArtefactsPolicy;

int checks = 0;
void Check(bool condition, string scenario)
{
    if (!condition) throw new InvalidOperationException(scenario);
    checks++;
}

foreach (bool egypt in new[] { false, true })
foreach (int biome in Enumerable.Range(-1, 9))
{
    int first = biome switch { 3 => 1, 5 => 5, 6 when egypt => 9, _ => 0 };
    Check(Policy.FirstItem(biome, egypt) == first, $"first item for biome {biome}, Egypt {egypt}");
    for (int item = -1; item <= 13; item++)
        Check(Policy.IsNativeItem(item, biome, egypt) == (first > 0 && item >= first && item < first + 4),
            $"native membership of {item} in biome {biome}, Egypt {egypt}");

    // Exercise every combination of config, authority, challenge and the two unlock paths.
    for (int mask = 0; mask < 32; mask++)
    {
        bool enabled = (mask & 1) != 0, authority = (mask & 2) != 0, challenge = (mask & 4) != 0;
        bool stoneKeep = (mask & 8) != 0, unlockedNative = (mask & 16) != 0;
        bool expected = first != 0 && enabled && authority && !challenge && (stoneKeep || unlockedNative);
        Check(Policy.CanPlaceShrines(biome, egypt, enabled, authority, challenge, stoneKeep, unlockedNative) == expected,
            $"shrine gate for biome {biome}, Egypt {egypt}, flags {mask}");
    }
}

int index = 0;
foreach (int expected in new[] { 1, 2, 3, 4, 1, 2, 3, 4, 1 })
{
    index = Policy.NextShrineItem(index);
    Check(index == expected, "four-item cycle always skips item None");
}
Check(Policy.NextShrineItem(-1) == 1 && Policy.NextShrineItem(25) == 1, "invalid indices reset to first item");

var ids = new HashSet<short>();
for (int item = 1; item <= 12; item++)
for (int slot = 0; slot < 8; slot++)
{
    short id = Policy.DependencySyncId(item, slot);
    Check(id is >= 30300 and <= 30399 && ids.Add(id), $"reserved and unique ID for {item}/{slot}");
}
Check(Policy.DependencySyncId(1, 0) == 30300 && Policy.DependencySyncId(12, 7) == 30395, "ID endpoints are stable");
Check(Policy.DependencySyncId(12, 7) < 30396 && 30396 <= Policy.CrossWorldArtefactsSyncIdMax, "Cerberus Anubis slot fits cleanly inside reserved block without overlap");

Check(Policy.InsideTown(0f, 2f, -3f, 3f), "complete shrine footprint is between intact walls");
Check(!Policy.InsideTown(-1f, 2f, -3f, 3f), "left wall boundary is excluded");
Check(!Policy.InsideTown(1f, 2f, -3f, 3f), "right wall boundary is excluded");
Check(!Policy.InsideTown(0f, 2f, 3f, -3f), "inverted walls have no placement");
Check(!Policy.InsideTown(0f, 0f, -3f, 3f), "zero-width shrine is invalid");
Check(!Policy.InsideTown(float.NaN, 2f, -3f, 3f), "non-finite shrine center is invalid");
Check(Policy.Overlaps(0f, 2f, -4f, -2f), "touching castle, payable or sibling exclusion overlaps");
Check(Policy.Overlaps(0f, 2f, 1.9f, 3.9f), "partial overlap is rejected");
Check(!Policy.Overlaps(0f, 2f, 2.1f, 4.1f), "separate footprints fit");

Console.WriteLine($"Cross-world artefacts: PASS ({checks} assertions)");
