using System;
using System.Collections.Generic;
using System.Text.Json;
using static KingdomEnhancedMod.FarmPastureCritter;

namespace KingdomEnhancedMod;

internal enum FarmPastureCritter
{
    WhiteSheep, BrownSheep, Chicken, GrouseMale, GrouseFemale, PigGreece, PigClassic, PigBamboo,
    RabbitNorse, RabbitClassic, RabbitBamboo, RabbitGreece, Squirrel
}

internal static class FarmPasturePolicy
{
    internal const int Price = 12;
    internal const float PlotWidth = 3.25f;
    internal const float Width = 2f * PlotWidth;
    internal const float FarmRadius = 2.2f;
    internal const float WallClearance = 1.35f;

    internal static int FarmKeyMilli(float farmX) => (int)Math.Round(farmX * 100f);

    internal static FarmPastureSite Outside(float farmX, int side, float seedOffset, float outerDistance)
    {
        float distance = Math.Max(Math.Max(FarmRadius, side * seedOffset + PlotWidth / 2f), outerDistance);
        return new FarmPastureSite(farmX + side * (distance + 0.35f), side);
    }

    internal static bool Overlaps(FarmPastureSite site, float min, float max) => site.Min < max && min < site.Max;

    internal static bool OverlapsPlot(FarmPastureSite site, float centerX, float plotWidth)
    {
        float half = plotWidth * 0.5f;
        return Overlaps(site, centerX - half, centerX + half);
    }

    internal static float WallRoom(FarmPastureSite site, float wallX)
        => site.Side * (wallX - site.FarEdge) - WallClearance;

    internal static bool FitsWall(FarmPastureSite site, bool intact, float wallX)
        => intact && site.Side * (wallX - site.Side * WallClearance - site.FarEdge) > 0f;

    internal static bool Prefer(FarmPastureSite candidate, float room, FarmPastureSite current, float currentRoom)
        => room > currentRoom || (room >= currentRoom && candidate.Side < current.Side);

    internal static bool OwnsUnsettledPayment(bool settled, bool selected, bool completing, bool hasCompleting)
        => !settled && (completing || (selected && !hasCompleting));

    private static readonly FarmPastureCritter[][] Themes =
    {
        new[] { WhiteSheep, BrownSheep, Chicken, GrouseMale, GrouseFemale },
        new[] { PigGreece, PigClassic, PigBamboo, GrouseFemale, Chicken },
        new[] { WhiteSheep, BrownSheep, RabbitNorse, RabbitClassic, RabbitBamboo },
        new[] { GrouseMale, GrouseMale, GrouseFemale, GrouseFemale, Chicken, Chicken },
        new[] { Squirrel, Squirrel, RabbitNorse, GrouseMale, RabbitGreece }
    };

    internal static ReadOnlySpan<FarmPastureCritter> ThemeRoster(uint seed) => Themes[seed % 5u];

    internal static int SheepFrame(bool warmOat, bool night, bool moving, bool gathering, float time, int index)
    {
        float t = time < 0f || !float.IsFinite(time) ? 0f : time;
        int idx = Math.Max(0, index);
        if (night) return warmOat ? 15 : 14;
        if (moving) return (warmOat ? 10 : 2) + ((int)(t * 6f) + idx) % 4;
        if (gathering) return warmOat ? 10 + ((int)(t * 4f) + idx) % 4 : 6 + ((int)(t * 4f) + idx) % 2;
        return (warmOat ? 8 : 0) + ((int)(t * 2.2f) + idx) % 2;
    }
}

internal readonly struct FarmPastureSite
{
    internal readonly float NearEdge;
    internal readonly int Side;

    internal FarmPastureSite(float nearEdge, int side)
    {
        NearEdge = nearEdge;
        Side = side;
    }

    internal float FarEdge => NearEdge + Side * FarmPasturePolicy.Width;
    internal float Center => NearEdge + Side * FarmPasturePolicy.Width / 2f;
    internal float SignX => NearEdge + Side * 0.85f;
    internal float Min => Side < 0 ? FarEdge : NearEdge;
    internal float Max => Side < 0 ? NearEdge : FarEdge;

    internal bool SamePlacement(FarmPastureSite other)
        => Side == other.Side && FarmPasturePolicy.FarmKeyMilli(NearEdge) == FarmPasturePolicy.FarmKeyMilli(other.NearEdge);
}

internal sealed class FarmPasturePayment
{
    internal long Payer { get; private set; }
    internal bool Settled { get; private set; }

    internal bool TryArm(long payer)
    {
        if (payer == 0 || Payer != 0 || Settled) return false;
        Payer = payer;
        return true;
    }

    internal bool CanSettle(long payer, bool completed, int floatingCoins)
        => !Settled && payer != 0 && payer == Payer && completed && floatingCoins == FarmPasturePolicy.Price;

    internal void Settle() => Settled = true;
    internal void Release() => Payer = 0;
}

internal sealed class FarmPastureRecord
{
    public string Campaign { get; set; }
    public int Land { get; set; }
    public int FarmKeyMilli { get; set; }
    public int Side { get; set; }
    public float NearEdge { get; set; }

    internal FarmPastureSite Site => new FarmPastureSite(NearEdge, Side);
}

internal sealed class FarmPastureDocument
{
    private sealed class WireDocument
    {
        public List<string> Campaigns { get; set; }
        public List<FarmPastureRecord> Farms { get; set; }
    }

    public List<string> Campaigns { get; set; } = new List<string>();

    private readonly List<FarmPastureRecord> _farms = new List<FarmPastureRecord>();
    private readonly Dictionary<(string Campaign, int Land, int FarmKeyMilli), FarmPastureRecord> _byFarm = new();
    private readonly Dictionary<(string Campaign, int Land), List<FarmPastureRecord>> _byLand = new();

    internal IReadOnlyList<FarmPastureRecord> Farms => _farms;

    internal FarmPastureRecord Find(string campaign, int land, int farmKeyMilli)
        => _byFarm.TryGetValue((campaign, land, farmKeyMilli), out var farm) ? farm : null;

    internal IReadOnlyList<FarmPastureRecord> Enumerate(string campaign, int land)
        => _byLand.TryGetValue((campaign, land), out var farms) ? farms : Array.Empty<FarmPastureRecord>();

    internal bool TryAdd(FarmPastureRecord farm)
    {
        if (!_byFarm.TryAdd((farm.Campaign, farm.Land, farm.FarmKeyMilli), farm)) return false;
        var key = (farm.Campaign, farm.Land);
        if (!_byLand.TryGetValue(key, out var farms)) _byLand.Add(key, farms = new List<FarmPastureRecord>());
        farms.Add(farm);
        _farms.Add(farm);
        return true;
    }

    internal void Remove(FarmPastureRecord farm)
    {
        if (!_farms.Remove(farm)) return;
        _byFarm.Remove((farm.Campaign, farm.Land, farm.FarmKeyMilli));
        var key = (farm.Campaign, farm.Land);
        var farms = _byLand[key];
        farms.Remove(farm);
        if (farms.Count == 0) _byLand.Remove(key);
    }

    internal string Encode() => JsonSerializer.Serialize(new WireDocument { Campaigns = Campaigns, Farms = _farms });

    internal static FarmPastureDocument Decode(string value)
    {
        if (string.IsNullOrEmpty(value)) return new FarmPastureDocument();
        var wire = JsonSerializer.Deserialize<WireDocument>(value);
        if (wire?.Campaigns == null || wire.Farms == null) throw new FormatException("Invalid pasture document");
        var guids = new HashSet<string>(StringComparer.Ordinal);
        foreach (string guid in wire.Campaigns)
            if (!Guid.TryParseExact(guid, "N", out _) || !guids.Add(guid)) throw new FormatException("Invalid pasture campaign GUID");
        var doc = new FarmPastureDocument { Campaigns = wire.Campaigns };
        foreach (FarmPastureRecord farm in wire.Farms)
            if (farm?.Campaign == null || (!guids.Contains(farm.Campaign) && !farm.Campaign.StartsWith("challenge:", StringComparison.Ordinal))
                || farm.Land < 0 || (farm.Side != -1 && farm.Side != 1) || !float.IsFinite(farm.NearEdge)
                || !doc.TryAdd(farm))
                throw new FormatException("Invalid pasture site");
        return doc;
    }
}

internal enum FarmPasturePhase { Idle, Bucket, Scatter, Scoop, Carry, Throw, Flight }

internal sealed class FarmPastureCycle
{
    internal const float FeedFishSeconds = 4f;
    private const float IdleSeconds = 27f;
    private const float BucketSeconds = 2f;
    private const float ScatterSeconds = 1.6f;
    private const float ScoopSeconds = 2f;
    private const float CarrySeconds = 1.8f;
    private const float ThrowSeconds = 0.8f;
    private const float FlightSeconds = 0.8f;
    private uint _random;
    private int _cyclesUntilGold;
    private float _elapsed;

    internal FarmPastureCycle(uint seed)
    {
        _random = seed == 0 ? 1u : seed;
        _cyclesUntilGold = 1 + Next(2);
        _elapsed = Next(60) * 0.1f;
    }

    internal FarmPasturePhase Phase { get; private set; }
    internal bool Resting { get; private set; }
    internal float Progress => _elapsed / Duration(Phase);
    internal float FishFeedLeft { get; private set; }
    internal bool Gathering => !Resting && (Phase == FarmPasturePhase.Scatter || Phase == FarmPasturePhase.Scoop);
    internal bool HasManure => !Resting && (Phase == FarmPasturePhase.Scatter && Progress >= 0.6f
        || Phase == FarmPasturePhase.Scoop && Progress < 0.75f);
    internal int Tick(float dt, bool day)
    {
        Resting = !day && Phase != FarmPasturePhase.Flight;
        if (!float.IsFinite(dt) || dt <= 0f) return 0;
        FishFeedLeft = Math.Max(0f, FishFeedLeft - dt);
        int coins = 0;
        while (!Resting && dt > 0f)
        {
            float remaining = Duration(Phase) - _elapsed;
            if (dt < remaining)
            {
                _elapsed += dt;
                break;
            }

            dt -= remaining;
            _elapsed = 0f;
            if (Phase != FarmPasturePhase.Flight)
            {
                Phase++;
                continue;
            }

            Phase = FarmPasturePhase.Idle;
            FishFeedLeft = Math.Max(0f, FeedFishSeconds - dt);
            if (--_cyclesUntilGold == 0)
            {
                coins += 2 + Next(3);
                _cyclesUntilGold = 1 + Next(2);
            }
            Resting = !day;
        }
        return coins;
    }

    internal static float Duration(FarmPasturePhase phase) => phase switch
    {
        FarmPasturePhase.Idle => IdleSeconds,
        FarmPasturePhase.Bucket => BucketSeconds,
        FarmPasturePhase.Scatter => ScatterSeconds,
        FarmPasturePhase.Scoop => ScoopSeconds,
        FarmPasturePhase.Carry => CarrySeconds,
        FarmPasturePhase.Throw => ThrowSeconds,
        _ => FlightSeconds
    };

    private int Next(uint max)
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return (int)(_random % max);
    }
}
