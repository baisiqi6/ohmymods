#if BIE6 && !ANDROID
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace KingdomEnhancedMod;

internal static class UndergroundMetroPolicy
{
    internal const int LandIndex = 15;
    internal const int RequiredFileCapacity = 16;
    internal const float HalfWidth = 80f;
    internal const float TileWidth = 8f;
    internal const float WalkClampX = 77.5f;
    internal const int FirstDiveCost = 12;
    internal const float EntryDoorRadius = .9f;
    internal const float ReturnDoorRadius = 2.4f;
    internal const float StationSignHeight = 1.5625f;
    internal const float TunnelDeckOffset = 1.4375f; // 46px from bottom of 180px tile (base=134 from top @ 32 PPU)
    internal const float TunnelCeilingHeight = 4.1875f; // 134px above deck (180 - 46 = 134 @ 32 PPU)

    internal readonly record struct Placement(string Resource, float X, bool FlipX = false);
    internal static bool ShouldBlockWalk(float x, int moveDir)
        => (x >= WalkClampX && moveDir > 0) || (x <= -WalkClampX && moveDir < 0);
    internal static bool IsNearSurfaceDoor(float playerX, float outpostX) => Math.Abs(playerX - outpostX) <= EntryDoorRadius;
    internal static bool IsNearReturnDoor(float playerX) => Math.Abs(playerX) <= ReturnDoorRadius;
    internal static bool IsSurfaceLand(int land) => land >= 0 && land < LandIndex && land != 12;

    internal static Placement[] BuildBackgroundSegments()
    {
        var segments = new Placement[20];
        for (int i = 0; i < segments.Length; i++)
        {
            float x = -HalfWidth + TileWidth * (i + .5f);
            float distance = Math.Abs(x);
            string resource = distance < 32 ? "bg_zone_b_256x180.png"
                : distance < 56 ? "bg_zone_a_clean_256x180.png" : "bg_zone_c_256x180.png";
            segments[i] = new Placement(resource, x);
        }
        return segments;
    }

    internal static Placement[] BuildStationSigns() => new[]
    {
        new Placement("station_sign_01.png", -48f), new Placement("station_sign_02.png", -36f),
        new Placement("station_sign_03.png", 36f), new Placement("station_sign_04.png", 48f)
    };

    internal static Placement[] BuildLandmarks()
    {
        var result = new List<Placement> { new Placement("central_power_station.png", 0f) };
        foreach (int side in new[] { -1, 1 })
        {
            bool flip = side < 0;
            result.Add(new Placement("blast_wall_lv1.png", side * 14f, flip));
            result.Add(new Placement("sentry_turret_t1.png", side * 16f, flip));
            result.Add(new Placement("metro_wreck_car.png", side * 22f, flip));
            result.Add(new Placement("metro_wreck_car.png", side * 48f, flip));
            result.Add(new Placement("spore_nest_outpost.png", side * 42f, flip));
            result.Add(new Placement("spore_nest_outpost.png", side * 62f, flip));
            result.Add(new Placement("spore_hive_mother.png", side * 74f, flip));
        }
        return result.ToArray();
    }
}

internal readonly record struct UndergroundTrip(int SourceLand, bool Unlocked, bool InUnderground);

internal sealed class UndergroundTripStoreDocument
{
    internal const string Key = "KEM.Underground.Trip.v1";
    internal const int MaxCampaigns = 32;
    internal const int MaxChars = 8192;
    private readonly List<KeyValuePair<string, UndergroundTrip>> _entries = new();

    internal UndergroundTrip GetOrDefault(string guid)
    {
        if (TryGuid(guid, out string normalized))
            foreach (var entry in _entries)
                if (entry.Key == normalized) return entry.Value;
        return default;
    }

    internal void Set(string guid, UndergroundTrip trip)
    {
        if (!TryGuid(guid, out string normalized) || !ValidTrip(trip))
            throw new ArgumentException("Invalid underground trip");
        _entries.RemoveAll(entry => entry.Key == normalized);
        _entries.Add(new KeyValuePair<string, UndergroundTrip>(normalized, trip));
        if (_entries.Count > MaxCampaigns) _entries.RemoveAt(0);
    }

    internal string Encode()
    {
        var values = new Dictionary<string, UndergroundTrip>();
        foreach (var entry in _entries) values.Add(entry.Key, entry.Value);
        string json = JsonSerializer.Serialize(values);
        if (json.Length > MaxChars) throw new InvalidOperationException("Underground trip document too large");
        return json;
    }

    internal static bool TryDecode(string json, out UndergroundTripStoreDocument document)
    {
        document = null;
        if (string.IsNullOrEmpty(json) || json.Length > MaxChars) return false;
        try
        {
            using var parsed = JsonDocument.Parse(json);
            if (parsed.RootElement.ValueKind != JsonValueKind.Object) return false;
            var decoded = new UndergroundTripStoreDocument();
            var seen = new HashSet<string>();
            foreach (var entry in parsed.RootElement.EnumerateObject())
            {
                if (seen.Count >= MaxCampaigns || !TryGuid(entry.Name, out string key) || !seen.Add(key)
                    || entry.Value.ValueKind != JsonValueKind.Object) return false;
                var fields = new HashSet<string>();
                int source = -1;
                bool unlocked = false, underground = false;
                foreach (var field in entry.Value.EnumerateObject())
                {
                    if (!fields.Add(field.Name)) return false;
                    switch (field.Name)
                    {
                        case nameof(UndergroundTrip.SourceLand):
                            if (field.Value.ValueKind != JsonValueKind.Number || !field.Value.TryGetInt32(out source)) return false;
                            break;
                        case nameof(UndergroundTrip.Unlocked):
                        case nameof(UndergroundTrip.InUnderground):
                            if (field.Value.ValueKind != JsonValueKind.True && field.Value.ValueKind != JsonValueKind.False) return false;
                            if (field.Name == nameof(UndergroundTrip.Unlocked)) unlocked = field.Value.GetBoolean();
                            else underground = field.Value.GetBoolean();
                            break;
                        default: return false;
                    }
                }
                var trip = new UndergroundTrip(source, unlocked, underground);
                if (fields.Count != 3 || !ValidTrip(trip)) return false;
                decoded.Set(key, trip);
            }
            document = decoded;
            return true;
        }
        catch (JsonException) { return false; }
    }

    private static bool ValidTrip(UndergroundTrip trip)
        => UndergroundMetroPolicy.IsSurfaceLand(trip.SourceLand) && (!trip.InUnderground || trip.Unlocked);

    private static bool TryGuid(string value, out string normalized)
    {
        normalized = null;
        if (value?.Length != 36 || !Guid.TryParseExact(value, "D", out Guid id) || id == Guid.Empty) return false;
        normalized = id.ToString("D");
        return true;
    }
}
#endif
