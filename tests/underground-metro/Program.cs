using KingdomEnhancedMod;
using static KingdomEnhancedMod.UndergroundMetroPolicy;

int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    checks++;
}

Check(LandIndex == 15 && RequiredFileCapacity == 16 && FirstDiveCost == 12, "physical capacity/cost");
var segments = BuildBackgroundSegments();
Check(segments.Length == 20, "segment count");
for (int i = 0; i < segments.Length; i++)
{
    Check(segments[i].X == -76 + 8 * i, "segment center");
    float x = Math.Abs(segments[i].X);
    Check(segments[i].Resource == (x < 32 ? "bg_zone_b_256x180.png" : x < 56 ? "bg_zone_a_clean_256x180.png" : "bg_zone_c_256x180.png"), "zone");
}
Check(segments[0].X - TileWidth / 2 == -HalfWidth && segments[^1].X + TileWidth / 2 == HalfWidth, "coverage");
Check(BuildStationSigns().Select(s => s.X).SequenceEqual(new[] { -48f, -36f, 36f, 48f }), "sign positions");
Check(BuildLandmarks().Count(x => x.Resource == "central_power_station.png" && x.X == 0) == 1, "power station");
Check(BuildLandmarks().All(x => x.FlipX == (x.X < 0)), "mirroring");
foreach (var mark in BuildLandmarks().Where(x => x.X != 0))
    Check(BuildLandmarks().Any(other => other.X == -mark.X && other.Resource == mark.Resource), "paired landmarks");
Check(ShouldBlockWalk(77.5f, 1) && ShouldBlockWalk(-77.5f, -1), "outward clamp");
Check(!ShouldBlockWalk(77.5f, -1) && !ShouldBlockWalk(-77.5f, 1) && !ShouldBlockWalk(77.49f, 1), "inward clamp");
Check(IsNearSurfaceDoor(.9f, 0) && !IsNearSurfaceDoor(2.03f, 0), "surface payment separation");
Check(IsNearReturnDoor(-2.4f) && !IsNearReturnDoor(2.41f), "return radius");
var doc = new UndergroundTripStoreDocument();
string a = Guid.NewGuid().ToString("D"), b = Guid.NewGuid().ToString("D");
doc.Set(a, new UndergroundTrip(13, true, true));
doc.Set(b, new UndergroundTrip(0, true, false));
Check(UndergroundTripStoreDocument.TryDecode(doc.Encode(), out var read), "roundtrip");
Check(read.GetOrDefault(a).InUnderground && read.GetOrDefault(a).SourceLand == 13, "campaign A");
Check(read.GetOrDefault(b).Unlocked && !read.GetOrDefault(b).InUnderground, "campaign B");
Check(!read.GetOrDefault(Guid.NewGuid().ToString("D")).Unlocked, "isolated defaults");
foreach (string bad in new[] { "", "[]", "{", new string(' ', 8193), "{\"invalid\":{}}",
    $"{{\"{a}\":{{\"SourceLand\":15,\"Unlocked\":true,\"InUnderground\":true}}}}",
    $"{{\"{a}\":{{\"SourceLand\":0,\"Unlocked\":false,\"InUnderground\":true}}}}",
    $"{{\"{a}\":{{\"SourceLand\":0,\"Unlocked\":true}}}}",
    $"{{\"{a}\":{{\"SourceLand\":0,\"Unlocked\":true,\"InUnderground\":false,\"extra\":1}}}}",
    $"{{\"{a}\":{{\"SourceLand\":0,\"SourceLand\":1,\"Unlocked\":true,\"InUnderground\":false}}}}" })
    Check(!UndergroundTripStoreDocument.TryDecode(bad, out _), "reject malformed");
for (int i = 0; i < 32; i++) doc.Set(Guid.NewGuid().ToString("D"), new UndergroundTrip(1, true, false));
Check(!doc.GetOrDefault(a).Unlocked && UndergroundTripStoreDocument.TryDecode(doc.Encode(), out _), "bounded store");
var tooMany = Enumerable.Range(0, 33).Select(_ =>
    $"\"{Guid.NewGuid():D}\":{{\"SourceLand\":0,\"Unlocked\":true,\"InUnderground\":false}}");
Check(!UndergroundTripStoreDocument.TryDecode("{" + string.Join(",", tooMany) + "}", out _), "reject over-capacity input");
Check(!UndergroundTripStoreDocument.TryDecode($"{{\"{a}\":{{\"SourceLand\":12,\"Unlocked\":true,\"InUnderground\":false}}}}", out _), "reject palace origin");
Check(BuildStationSigns().Length == 4 && StationSignHeight == 1.5625f
    && TunnelDeckOffset == 1.4375f && TunnelCeilingHeight == 4.1875f, "sign & deck alignment");
Console.WriteLine($"Underground metro policy: {checks} checks passed.");
