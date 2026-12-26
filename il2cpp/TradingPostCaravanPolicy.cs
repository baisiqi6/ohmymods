using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace KingdomEnhancedMod;

internal static class TradingPostCaravanAtlas
{
    internal readonly record struct Layout(string Name, int Columns, int Rows, int FrameWidth, int FrameHeight)
    {
        internal int Width => Columns * FrameWidth;
        internal int Height => Rows * FrameHeight;
        internal (int X, int Y) FrameOrigin(int index)
        {
            if (index < 0 || index >= Columns * Rows) throw new ArgumentOutOfRangeException(nameof(index));
            return (index % Columns * FrameWidth, (Rows - 1 - index / Columns) * FrameHeight);
        }
    }
    internal static readonly Layout Post = new("TradingPostAtlas", 2, 2, 224, 96);
    internal static readonly Layout Chest = new("TradingChestAtlas", 3, 1, 32, 32);
    internal static readonly Layout Stall = new("PortalMarketStallAtlas", 2, 1, 128, 96);
    internal static readonly Layout Banners = new("PortalMarketBannersAtlas", 5, 1, 32, 64);
    internal static readonly Layout Signs = new("TradingPostSignAtlas", 4, 1, 48, 48);
    internal const float PixelsPerUnit = 32f;
}

internal enum CaravanState : byte { Idle, Walking, Trading, Retreating }
internal enum CaravanStopKind : byte { Transit, Campfire, Settlement, Dock, PortalMarket, Home }
internal readonly record struct CaravanStop(float X, CaravanStopKind Kind, bool Warp = false);
internal readonly record struct CaravanPortal(float X, bool Original);
internal readonly record struct MarketRecord(int Key, ForeignMercenaryKind Kind, bool Built);
internal readonly record struct PostRecord(int? PostKey, bool Built, int ChestCoins);
internal readonly record struct CaravanRecord(CaravanState State, int XKey, int Direction, int RouteIndex, int ValidStops, int MarketStops, string RouteSpec = "");

internal static class TradingPostCaravanPolicy
{
    internal const int PostRebuildPrice = 10, CaravanDispatchPrice = 5, PortalMarketBuildPrice = 12,
        ChestMaxCoins = 500, MaxStallCoinsPerStop = 3;
    internal const float ChestOffsetX = 2.1875f, ChestOffsetY = 0.1875f, DispatchOffsetX = -1.75f,
        BannerOffsetX = 2.25f, StallOffsetX = 4.65f, StopSeconds = 2.6f, FormationSpacing = 0.85f;
    internal const float MarketSignOffsetX = 7.45f;
    internal readonly record struct Exclusion(float X, float Radius);
    internal static int Key(float x) => checked((int)MathF.Round(x * 100f));
    internal static bool ValidX(float x) => float.IsFinite(x) && Math.Abs(x) < 100000f;

    internal static float? SelectFallbackPostX(float campfire, float left, float right,
        IEnumerable<Exclusion> exclusions, float? preferred = null, IEnumerable<Exclusion> fallbackOnlyExclusions = null)
    {
        if (!ValidX(campfire) || !ValidX(left) || !ValidX(right) || right <= left) return null;
        var structural = exclusions.Append(new Exclusion(campfire, 7f)).ToArray();
        var fallback = fallbackOnlyExclusions == null ? structural : structural.Concat(fallbackOnlyExclusions).ToArray();
        bool Safe(float x, Exclusion[] list, float edgeMargin) => ValidX(x) && x >= left + edgeMargin && x <= right - edgeMargin
            && list.All(e => Math.Abs(e.X - x) > e.Radius);
        if (preferred is float p && ValidX(p))
        {
            float quantized = Key(p) / 100f;
            // A chopped native MerchantSpawner site is already a known clearing; only verify structure/bounds clearances.
            if (Safe(quantized, structural, 4f)) return quantized;
        }
        for (float distance = 8f; distance <= Math.Max(campfire - left, right - campfire); distance += 0.5f)
        {
            if (Safe(campfire + distance, fallback, 7f)) return campfire + distance;
            if (Safe(campfire - distance, fallback, 7f)) return campfire - distance;
        }
        return null;
    }

    internal static int ComputeStallStopCoins(CaravanStopKind kind, int joinedCivilians, bool builtMarket)
        => kind is CaravanStopKind.Settlement or CaravanStopKind.Dock or CaravanStopKind.PortalMarket
            ? Math.Clamp(2 + (joinedCivilians > 0 || builtMarket ? 1 : 0), 0, MaxStallCoinsPerStop)
            : 0;

    internal static int ChestFrame(int coins) => coins <= 0 ? 0 : coins < 30 ? 1 : 2;
    internal static int SignFrame(TradingPostCaravanSyncCodec.PurchaseKind kind) => kind switch
    {
        TradingPostCaravanSyncCodec.PurchaseKind.Rebuild => 0,
        TradingPostCaravanSyncCodec.PurchaseKind.Dispatch => 1,
        TradingPostCaravanSyncCodec.PurchaseKind.Market => 2,
        TradingPostCaravanSyncCodec.PurchaseKind.Recruit => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
    internal static int ComputeMaxPayableToPlayer(int chestCoins, int playerCoins, int walletTotalCapacity, bool bottomlessPurseEnabled)
        => Math.Min(Math.Clamp(chestCoins, 0, ChestMaxCoins),
            Math.Max(0, Math.Clamp(walletTotalCapacity, 0, bottomlessPurseEnabled ? 1000 : 30) - Math.Max(0, playerCoins)));
    internal static int Deposit(int chestCoins, int profit) => (int)Math.Clamp((long)chestCoins + Math.Max(0, profit), 0, ChestMaxCoins);
    internal static int Profit(int validStops, int builtPortalMarketStops) => 14 + 5 * validStops + 4 * builtPortalMarketStops;
    internal static int RetreatProfit(int validStops, int builtPortalMarketStops)
        => validStops <= 0 ? 0 : Profit(validStops, builtPortalMarketStops) / 2;
    internal static int MarketSideSign(float x, float right) => x + MarketSignOffsetX + 1f <= right ? 1 : -1;
    internal static float MarketSignX(float portalX, int side) => portalX + side * MarketSignOffsetX;
    internal static bool ShouldShowRecruitSign(bool marketBuilt, bool mercenariesAvailable, int activeCount, int maxCap)
        => marketBuilt && mercenariesAvailable && maxCap > 0 && activeCount < maxCap;
    internal static bool CoinsPaid(int before, int after, int price) => price > 0 && before >= price && after >= 0 && after <= before - price;

    internal static string EncodeRoute(IReadOnlyList<CaravanStop> route)
    {
        if (route == null || route.Count == 0) return "";
        return string.Join(";", route.Select(s => FormattableString.Invariant($"{(int)s.Kind}:{Key(s.X)}:{(s.Warp ? 1 : 0)}")));
    }

    internal static bool TryDecodeRoute(string spec, List<CaravanStop> dest)
    {
        dest.Clear();
        if (string.IsNullOrEmpty(spec)) return false;
        var items = spec.Split(';');
        if (items.Length > 128) return false;
        foreach (var item in items)
        {
            var parts = item.Split(':');
            if (parts.Length != 3
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int kind)
                || kind < (int)CaravanStopKind.Transit || kind > (int)CaravanStopKind.Home
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int xKey)
                || Math.Abs((long)xKey) >= 10000000
                || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int warp)
                || warp is not (0 or 1))
            {
                dest.Clear();
                return false;
            }
            dest.Add(new CaravanStop(xKey / 100f, (CaravanStopKind)kind, warp == 1));
        }
        return dest.Count > 0;
    }

    internal static List<CaravanStop> BuildRoute(float post, float campfire, IEnumerable<float> settlements,
        float? dock, IEnumerable<float> enemyPortals, IEnumerable<CaravanPortal> portals)
    {
        var route = new List<CaravanStop> { new(campfire, CaravanStopKind.Campfire) };
        route.AddRange(settlements.Where(ValidX).Distinct().OrderBy(x => Math.Abs(x - campfire)).ThenBy(x => x)
            .Select(x => new CaravanStop(x, CaravanStopKind.Settlement)));
        if (dock is float d && ValidX(d) && !enemyPortals.Any(x => x >= Math.Min(d, campfire) && x <= Math.Max(d, campfire)))
            route.Add(new(d, CaravanStopKind.Dock));
        var active = portals.Where(p => ValidX(p.X)).Distinct().OrderBy(p => p.X).ToArray();
        var originals = active.Where(p => p.Original).ToArray();
        if (active.Length >= 2 && originals.Length > 0)
        {
            float entry = active.OrderBy(p => Math.Abs(p.X - route[^1].X)).First().X;
            route.Add(new(entry, CaravanStopKind.Transit));
            foreach (var p in originals) route.Add(new(p.X, CaravanStopKind.PortalMarket, p.X != route[^1].X));
            float exit = active.OrderBy(p => Math.Abs(p.X - post)).First().X;
            route.Add(new(exit, CaravanStopKind.Transit, exit != route[^1].X));
        }
        route.Add(new(post, CaravanStopKind.Home));
        return route;
    }

    internal static void AssignMarkets(List<MarketRecord> records, IEnumerable<CaravanPortal> portals)
    {
        foreach (var portal in portals.Where(p => p.Original && ValidX(p.X)).OrderBy(p => p.X))
        {
            int key = Key(portal.X);
            if (records.Exists(r => Math.Abs((long)r.Key - key) <= 25)) continue;
            for (int i = 0; i < ForeignMercenaryCatalog.Count; i++)
            {
                var kind = (ForeignMercenaryKind)i;
                if (records.Exists(r => r.Kind == kind)) continue;
                records.Add(new(key, kind, false));
                break;
            }
        }
    }
}

internal sealed class TradingPostCaravanSaveDocument
{
    internal const string PrefsKey = "KEM_TradingPostCaravan_v1";
    internal List<string> Campaigns { get; } = new();
    internal SortedDictionary<int, string> Challenges { get; } = new();
    internal Dictionary<(string Campaign, int Land), Island> Islands { get; } = new();

    internal sealed class Island
    {
        internal PostRecord Post;
        internal CaravanRecord? Caravan;
        internal List<MarketRecord> Markets { get; } = new();
        internal Island Copy()
        {
            var result = new Island { Post = Post, Caravan = Caravan };
            result.Markets.AddRange(Markets);
            return result;
        }
    }

    internal static bool ValidGuid(string value) => Guid.TryParseExact(value, "N", out var guid) && guid != Guid.Empty;
    internal void DeleteIsland(string campaign, int land) => Islands.Remove((campaign, land));
    internal void Prune()
    {
        foreach (var key in Islands.Keys.ToArray())
            if (!Campaigns.Contains(key.Campaign) && !Challenges.ContainsValue(key.Campaign)) Islands.Remove(key);
    }

    internal string Encode()
    {
        var lines = new List<string> { "v1" };
        foreach (var campaign in Campaigns) lines.Add("C|" + campaign);
        foreach (var challenge in Challenges) lines.Add(FormattableString.Invariant($"H|{challenge.Key}|{challenge.Value}"));
        foreach (var entry in Islands.OrderBy(p => p.Key.Campaign, StringComparer.Ordinal).ThenBy(p => p.Key.Land))
        {
            var post = entry.Value.Post;
            if (post.PostKey is int key)
            {
                lines.Add(FormattableString.Invariant($"P|{entry.Key.Campaign}|{entry.Key.Land}|{key}|{(post.Built ? 1 : 0)}|{post.ChestCoins}"));
                if (post.Built && entry.Value.Caravan is { State: not CaravanState.Idle } c)
                    lines.Add(string.IsNullOrEmpty(c.RouteSpec)
                        ? FormattableString.Invariant($"K|{entry.Key.Campaign}|{entry.Key.Land}|{(int)c.State}|{c.XKey}|{c.Direction}|{c.RouteIndex}|{c.ValidStops}|{c.MarketStops}")
                        : FormattableString.Invariant($"K|{entry.Key.Campaign}|{entry.Key.Land}|{(int)c.State}|{c.XKey}|{c.Direction}|{c.RouteIndex}|{c.ValidStops}|{c.MarketStops}|{c.RouteSpec}"));
            }
            foreach (var market in entry.Value.Markets.OrderBy(m => m.Key))
                lines.Add(FormattableString.Invariant($"M|{entry.Key.Campaign}|{entry.Key.Land}|{market.Key}|{(int)market.Kind}|{(market.Built ? 1 : 0)}"));
        }
        return string.Join("\n", lines);
    }

    internal static TradingPostCaravanSaveDocument Decode(string text)
    {
        var result = new TradingPostCaravanSaveDocument();
        if (string.IsNullOrEmpty(text)) return result;
        var lines = text.Split('\n').Select(s => s.TrimEnd('\r').Split('|')).ToArray();
        if (lines[0].Length != 1 || lines[0][0] != "v1") return result;
        static bool Int(string s, out int value) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        foreach (var p in lines.Skip(1))
        {
            if (p[0] == "C") result.Campaigns.Add(p.Length == 2 && ValidGuid(p[1]) && !result.Campaigns.Contains(p[1]) ? p[1] : "");
            else if (p.Length == 3 && p[0] == "H" && Int(p[1], out int id) && id > 0 && ValidGuid(p[2])) result.Challenges.TryAdd(id, p[2]);
        }
        foreach (var p in lines.Skip(1))
        {
            if (p.Length < 4 || !ValidGuid(p[1]) || !result.Campaigns.Contains(p[1]) && !result.Challenges.ContainsValue(p[1])
                || !Int(p[2], out int land) || land < 0 || land > 64) continue;
            if (p.Length == 6 && Int(p[3], out int key) && Math.Abs((long)key) < 10000000
                && Int(p[4], out int a) && Int(p[5], out int b))
            {
                if (p[0] == "P" && a is 0 or 1 && b >= 0 && b <= TradingPostCaravanPolicy.ChestMaxCoins && (a == 1 || b == 0))
                {
                    var island = Get(p[1], land);
                    if (!island.Post.PostKey.HasValue) island.Post = new(key, a == 1, b);
                }
                else if (p[0] == "M" && a >= 0 && a < ForeignMercenaryCatalog.Count && b is 0 or 1)
                {
                    var island = Get(p[1], land);
                    if (!island.Markets.Exists(m => m.Kind == (ForeignMercenaryKind)a || Math.Abs((long)m.Key - key) <= 25))
                        island.Markets.Add(new(key, (ForeignMercenaryKind)a, b == 1));
                }
            }
            else if (p.Length is 9 or 10 && p[0] == "K"
                && Int(p[3], out int state) && state >= (int)CaravanState.Walking && state <= (int)CaravanState.Retreating
                && Int(p[4], out int xKey) && Math.Abs((long)xKey) < 10000000
                && Int(p[5], out int dir) && dir is -1 or 1
                && Int(p[6], out int routeIdx) && routeIdx is >= 0 and <= 128
                && Int(p[7], out int validStops) && validStops is >= 0 and <= 128
                && Int(p[8], out int marketStops) && marketStops is >= 0 and <= ForeignMercenaryCatalog.Count)
            {
                string routeSpec = "";
                if (p.Length == 10)
                {
                    var routeStops = new List<CaravanStop>();
                    if (!TradingPostCaravanPolicy.TryDecodeRoute(p[9], routeStops) || routeIdx > routeStops.Count) continue;
                    routeSpec = TradingPostCaravanPolicy.EncodeRoute(routeStops);
                }
                var island = Get(p[1], land);
                if (!island.Caravan.HasValue)
                    island.Caravan = new((CaravanState)state, xKey, dir, routeIdx, validStops, marketStops, routeSpec);
            }
        }
        foreach (var key in result.Islands.Keys.ToArray())
        {
            var island = result.Islands[key];
            if (island.Caravan.HasValue && !island.Post.Built) island.Caravan = null;
            if (!island.Post.PostKey.HasValue && island.Markets.Count == 0 && !island.Caravan.HasValue)
                result.Islands.Remove(key);
        }
        return result;

        Island Get(string campaign, int land)
        {
            if (!result.Islands.TryGetValue((campaign, land), out var island)) result.Islands.Add((campaign, land), island = new());
            return island;
        }
    }
}
