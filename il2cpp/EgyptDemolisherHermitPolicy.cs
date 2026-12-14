using System;
using System.Collections.Generic;
using System.Text.Json;

namespace KingdomEnhancedMod;

internal static class EgyptDemolisherHermitPolicy
{
    internal const int EgyptBiome = 6;
    internal const int GreeceBiome = 5;
    internal const int HermitTypeId = 7;
    internal const short HermitSyncId = 933;
    internal const string PrefsKey = "KEM_EgyptDemolisherCabin_v1";

    internal sealed record Placement(int Slot, string Guid, int BiomeIndex, int CabinLand, bool HasCabinX, float CabinX);

    internal static bool CanUseCabin(bool enabled, bool isOnline, bool hasWorldAuth, int challenge)
        => enabled && !isOnline && hasWorldAuth && challenge == 0;

    internal static bool ShouldPlaceCabin(int biome, int land, int greeceLand, Placement placement)
        => biome == GreeceBiome ? land == greeceLand
            : PerIslandGemSupplyPolicy.IsDemolisherForestLand(biome, land)
                && (placement == null || (placement.BiomeIndex == biome && placement.CabinLand == land));

    internal static bool TryReadPlacements(string raw, out Dictionary<int, Placement> placements)
    {
        placements = new();
        if (raw == null) return true;
        try
        {
            var rows = JsonSerializer.Deserialize<Placement[]>(raw);
            if (rows == null) return false;
            var guids = new HashSet<Guid>();
            foreach (var row in rows)
            {
                if (row == null || row.Slot < 0
                    || !PerIslandGemSupplyPolicy.IsDemolisherForestLand(row.BiomeIndex, row.CabinLand)
                    || !float.IsFinite(row.CabinX) || !PerIslandGemSupplyPolicy.ValidGuid(row.Guid)
                    || !guids.Add(Guid.Parse(row.Guid)) || !placements.TryAdd(row.Slot, row))
                    return false;
            }
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    internal static string WritePlacements(IReadOnlyList<Placement> placements)
        => JsonSerializer.Serialize(placements);
}
