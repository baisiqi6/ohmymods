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

// All interactions occupy disjoint intervals, including the native return gate.
var nodes = UndergroundCampaignPolicy.Nodes;
Check(nodes.Length == 19, "all campaign nodes");
foreach (var node in nodes)
{
    Check(UndergroundCampaignPolicy.Resolve(node.X) == node, "resolve exact anchor");
    Check(Math.Abs(node.X) - node.Radius > ReturnDoorRadius, "door separation");
    foreach (var other in nodes.Where(n => n != node))
        Check(Math.Abs(node.X - other.X) > node.Radius + other.Radius, "non-overlapping interaction radii");
}
Check(UndergroundCampaignPolicy.Resolve(0) == null && UndergroundCampaignPolicy.Resolve(77) == null && UndergroundCampaignPolicy.Resolve(float.NaN) == null, "no unrelated interaction");
Check(UndergroundCampaignPolicy.ShouldBlockPlayerWalk(20.8f, 1, 0) && !UndergroundCampaignPolicy.ShouldBlockPlayerWalk(20.2f, 1, 0) && !UndergroundCampaignPolicy.ShouldBlockPlayerWalk(20.8f, -1, 0), "right inner wreck blocks outward while anchor stays reachable");
Check(UndergroundCampaignPolicy.ShouldBlockPlayerWalk(-20.8f, -1, 0) && !UndergroundCampaignPolicy.ShouldBlockPlayerWalk(-20.2f, -1, 0) && !UndergroundCampaignPolicy.ShouldBlockPlayerWalk(-20.8f, 1, 0) && !UndergroundCampaignPolicy.ShouldBlockPlayerWalk(25f, -1, 0), "left inner wreck blocks outward and never traps inward return");
Check(UndergroundCampaignPolicy.ShouldBlockPlayerWalk(20.8f, 1, 1) && !UndergroundCampaignPolicy.ShouldBlockPlayerWalk(-20.8f, -1, 1), "clearing left inner wreck does not open right wing");
Check(UndergroundCampaignPolicy.ShouldBlockPlayerWalk(46.8f, 1, 1 << 2) && !UndergroundCampaignPolicy.ShouldBlockPlayerWalk(46.2f, 1, 1 << 2) && !UndergroundCampaignPolicy.ShouldBlockPlayerWalk(20.8f, 1, 1 << 2), "outer right wreck blocks outward at 46.8 after inner cleared");
Check(!UndergroundCampaignPolicy.ShouldBlockPlayerWalk(46.8f, 1, (1 << 2) | (1 << 3)) && UndergroundCampaignPolicy.ShouldBlockPlayerWalk(77.5f, 1, 15), "cleared wing opens up to tunnel clamp");
Check(UndergroundCampaignPolicy.ClampPlayerX(25f, 0) == 20.8f && UndergroundCampaignPolicy.ClampPlayerX(-25f, 0) == -20.8f && UndergroundCampaignPolicy.ClampPlayerX(20.2f, 0) == 20.2f, "continuous walk clamps to inner wrecks");
Check(UndergroundCampaignPolicy.ClampPlayerX(-25f, 1) == -25f && UndergroundCampaignPolicy.ClampPlayerX(-50f, 1) == -46.8f && UndergroundCampaignPolicy.ClampPlayerX(25f, 1) == 20.8f, "left inner clear clamps only left wing to outer wreck");
Check(UndergroundCampaignPolicy.ClampPlayerX(25f, 4) == 25f && UndergroundCampaignPolicy.ClampPlayerX(50f, 4) == 46.8f && UndergroundCampaignPolicy.ClampPlayerX(-25f, 4) == -20.8f, "right inner clear clamps only right wing to outer wreck");
Check(UndergroundCampaignPolicy.ClampPlayerX(90f, 15) == 77.5f && UndergroundCampaignPolicy.ClampPlayerX(-90f, 15) == -77.5f, "fully cleared tunnel still clamps to ends");
var battle = new UndergroundBattleEngine(new UndergroundCampaignState());
Check(battle.PowerHealth == 120 && battle.Friends.Count == 4 && battle.WallHealth[0] == 80 && battle.WallHealth[3] == 80, "initial garrison");
Check(battle.Quote(4.2f)?.Cost == 14 && battle.Quote(-4.2f)?.Cost == 4, "initial prices");
Check(battle.Quote(6.4f) == null && battle.Quote(8.8f) == null && battle.Quote(-6.4f) == null && battle.Quote(16.8f) == null, "initial unlocks and cap");
Check(battle.Quote(35) == null && battle.Quote(46.2f) == null && battle.Quote(55) == null, "blocked outer zones");
int coins = 300;
void Buy(UndergroundBattleEngine engine, float x, int price)
{
    var offer = engine.Quote(x) ?? throw new Exception("missing offer at " + x);
    Check(offer.Cost == price && coins >= price, "price and balance");
    var next = engine.Preview(offer) ?? throw new Exception("missing candidate");
    Check(UndergroundStateStoreDocument.Valid(next) && !ReferenceEquals(next, engine.State), "valid isolated preview");
    coins -= offer.Cost;
    engine.Commit(offer, next);
}
Buy(battle, 4.2f, 14);
Check(battle.PowerHealth == 200 && battle.Quote(4.2f) == null && battle.Quote(6.4f) == null, "power two and nest gate");
Buy(battle, -20.2f, 6);
Check(battle.Cutting[0] > 0 && battle.Quote(-35) == null && UndergroundCampaignPolicy.ShouldBlockPlayerWalk(-20.8f, -1, battle.EffectiveCleared), "paid clearance still blocks");
battle.Tick(0); Check(battle.Cutting[0] == 4 && battle.WaveTime == 45, "paused simulation");
battle.Tick(3.8f); Check(!UndergroundCampaignPolicy.Has(battle.EffectiveCleared, 0) && UndergroundCampaignPolicy.ShouldBlockPlayerWalk(-20.8f, -1, battle.EffectiveCleared), "cut time before four seconds");
battle.Tick(.3f); Check(UndergroundCampaignPolicy.Has(battle.EffectiveCleared, 0) && !UndergroundCampaignPolicy.ShouldBlockPlayerWalk(-20.8f, -1, battle.EffectiveCleared) && battle.Quote(-35)?.Cost == 4, "engineer clearance completes");
Buy(battle, -35, 4); Buy(battle, -35, 8); Buy(battle, -38.8f, 10);
Check(battle.WallHealth[1] == 160 && battle.State.Turrets[1] == 1 && battle.Quote(-38.8f) == null, "wall and turret upgrade gate");
var noEngineer = new UndergroundCampaignState(); noEngineer.Units[1] = 0;
var fallback = new UndergroundBattleEngine(noEngineer);
Buy(fallback, -20.2f, 6); fallback.Tick(7.8f);
Check(!UndergroundCampaignPolicy.Has(fallback.EffectiveCleared, 0), "fallback requires eight seconds");
fallback.Tick(.3f); Check(UndergroundCampaignPolicy.Has(fallback.EffectiveCleared, 0), "fallback prevents clearance deadlock");
var committed = new UndergroundBattleEngine(fallback.State);
Check(UndergroundCampaignPolicy.Has(committed.EffectiveCleared, 0), "durable clearance commitment survives reentry");

// Start with a fresh garrison and a finite treasury, then play both wings through the full campaign.
var campaignBattle = new UndergroundBattleEngine(new UndergroundCampaignState());
coins = 450;
int campaignReward = 0;
Buy(campaignBattle, 4.2f, 14);
for (int i = 0; i < 6; i++) Buy(campaignBattle, -4.2f, 4);
for (int i = 0; i < 2; i++) Buy(campaignBattle, -6.4f, 5);
Check(campaignBattle.Quote(-4.2f) == null && campaignBattle.Quote(-6.4f) == null, "per-wing recruitment caps and balance");
foreach (float x in new[] { -20.2f, 20.2f }) Buy(campaignBattle, x, 6);
foreach (float x in new[] { -13f, 13f }) Buy(campaignBattle, x, 8);
foreach (float x in new[] { -16.8f, 16.8f }) Buy(campaignBattle, x, 10);
void AdvanceUntil(Func<bool> condition, int seconds, string name)
{
    for (int i = 0; i < seconds * 10 && !condition() && !campaignBattle.Emergency; i++)
    {
        campaignBattle.Tick(.1f);
        coins += campaignBattle.Reward;
        campaignReward += campaignBattle.Reward;
        campaignBattle.ConsumeReward(campaignBattle.Reward);
    }
    Check(condition(), name + $" (time {campaignBattle.Time:F1}, destroyed {campaignBattle.State.Destroyed}, power {campaignBattle.PowerHealth}, units {string.Join(',', campaignBattle.State.Units)})");
}
AdvanceUntil(() => campaignBattle.Quote(4.2f) != null, 130, "destroy outpost unlocks power three");
Buy(campaignBattle, 4.2f, 24);
for (int i = 0; i < 4; i++) Buy(campaignBattle, 6.4f, 12);
foreach (float x in new[] { -13f, 13f }) Buy(campaignBattle, x, 14);
foreach (float x in new[] { -16.8f, 16.8f }) Buy(campaignBattle, x, 16);
foreach (float x in new[] { -35f, 35f }) { Buy(campaignBattle, x, 4); Buy(campaignBattle, x, 8); Buy(campaignBattle, x, 14); }
foreach (float x in new[] { -38.8f, 38.8f }) { Buy(campaignBattle, x, 10); Buy(campaignBattle, x, 16); }
foreach (float x in new[] { -46.2f, 46.2f }) Buy(campaignBattle, x, 10);
AdvanceUntil(() => campaignBattle.Quote(-55f) != null, 10, "outer zone opens");
foreach (float x in new[] { -55f, 55f }) { Buy(campaignBattle, x, 4); Buy(campaignBattle, x, 8); Buy(campaignBattle, x, 14); }
AdvanceUntil(() => campaignBattle.Quote(8.8f) != null, 250, "terminal hive unlocks railcar");
Buy(campaignBattle, 8.8f, 20);
AdvanceUntil(() => campaignBattle.State.Victory, 250, "complete six-nest campaign");
Check(campaignBattle.State.Destroyed == 63 && campaignBattle.State.Railcar && campaignBattle.State.Power == 3, "victory checkpoint");
Check(campaignReward == 80, "four outpost rewards and two terminal rewards exactly once");
Check(UndergroundCampaignPolicy.RewardCredit(20, 10, 60) == 20 && UndergroundCampaignPolicy.RewardCredit(20, 55, 60) == 5
    && UndergroundCampaignPolicy.RewardCredit(10, 60, 60) == 0 && UndergroundCampaignPolicy.RewardCredit(10, 70, 60) == 0, "reward allocation allows full-wallet overflow");
Check(campaignBattle.Friends.All(a => a.X is >= -77.5f and <= 77.5f), "actors stay within underground");

// Wave timing and defensive mechanisms are tested without an in-game clock.
var riotState = campaignBattle.State.Copy(); riotState.Waves = 2;
var riot = new UndergroundBattleEngine(riotState);
riot.Tick(44); Check(!riot.WaveActive, "45 second warmup");
riot.Tick(1.2f); Check(riot.Riot && riot.WaveActive && riot.Enemies.Count > 0, "third wave high-pressure riot");
bool railMoved = false;
for (int i = 0; i < 1500 && !riot.Emergency && riot.WaveActive; i++)
{
    riot.Tick(.1f);
    railMoved |= riot.Friends.Any(a => a.Kind == UndergroundUnitKind.Railcar && Math.Abs(a.X) > 1);
}
Check(railMoved, "railcar moves in combat");
Check(!riot.WaveActive && riot.State.Waves == 3 && !riot.Riot, "riot cleared as third completed wave");
// Isolate overheat with a durable enemy next to a T2 turret.
var turretBattle = new UndergroundBattleEngine(riotState);
turretBattle.Friends.Clear();
turretBattle.Enemies.Add(new UndergroundBattleEngine.Actor { Id = 99, Kind = UndergroundUnitKind.Brute, Wing = 0, X = -16, HP = 5000, MaxHP = 5000 });
for (int i = 0; i < 100 && !turretBattle.TurretCooling.Any(c => c > 0); i++) turretBattle.Tick(.1f);
Check(turretBattle.TurretCooling.Any(c => c >= 2.9f), "forced three-second overheat cooldown");
int coolingIndex = Array.FindIndex(turretBattle.TurretCooling, c => c >= 2.9f);
float coolingStart = turretBattle.TurretCooling[coolingIndex];
turretBattle.Tick(2.8f);
Check(turretBattle.TurretCooling[coolingIndex] > 0 && turretBattle.TurretCooling[coolingIndex] < coolingStart, "turret remains cooling before three seconds");
turretBattle.Tick(.2f); Check(turretBattle.TurretCooling[coolingIndex] == 0, "turret cooling ends after three seconds");
// Exercise per-actor mechanics with controlled positions and a live fixed-step clock.
UndergroundBattleEngine.Actor Enemy(UndergroundUnitKind kind, float x, int wing, float hp = 1000) =>
    new() { Id = 999, Wing = wing, X = x, Kind = kind, HP = hp, MaxHP = hp, Cooldown = 1000 };
foreach (bool buff in new[] { false, true })
{
    var firing = new UndergroundBattleEngine(new UndergroundCampaignState { Units = new[] { 1, buff ? 1 : 0, 0, 0, 0, 0 } });
    var trooper = firing.Friends.First();
    var dummy = Enemy(UndergroundUnitKind.Brute, -10, 0);
    firing.Enemies.Add(dummy);
    for (int i = 0; i < 30 && trooper.Shots < 5; i++) firing.Tick(.1f);
    Check(trooper.Shots == 5 && dummy.HP == 995, "five individually damaging tracer shots");
    for (int i = 0; i < 30 && trooper.Shots < 10; i++) firing.Tick(.1f);
    Check(trooper.Shots == 10 && dummy.HP == 990 && trooper.Action == MetroAction.Reload, "two bursts then reload");
    Check(Math.Abs(trooper.Cooldown - (buff ? 1.76f : 2.2f)) < .01f, "engineer reload timing");
    firing.Tick(trooper.Cooldown - .2f); Check(trooper.Shots == 10, "no premature reload shot");
    firing.Tick(.4f); Check(trooper.Shots > 0 && trooper.Shots < 10, "resume after reload");

    var bottle = new UndergroundBattleEngine(new UndergroundCampaignState { Units = new[] { 1, buff ? 1 : 0, 0, 0, 0, 0 } });
    for (int i = 0; i < 4; i++) bottle.Enemies.Add(Enemy(UndergroundUnitKind.Crawler, -10 - i * .2f, 0));
    bottle.Tick(.1f);
    Check(Math.Abs(bottle.Friends[0].Molotov - (buff ? 16f : 20f)) < .01f, "molotov cooldown with supply buff");
    Check(bottle.Effects.Any(e => e.Kind == "fire" && Math.Abs(e.Duration - 4.5f) < .01f), "molotov fire band duration");
}
var electroState = new UndergroundCampaignState { Power = 3, Cleared = 1, Destroyed = 1, Walls = new[] { 3, 0, 0, 1, 0, 0 }, Units = new int[6] };
var electro = new UndergroundBattleEngine(electroState);
var brute = Enemy(UndergroundUnitKind.Brute, -14.8f, 0, 100); brute.Cooldown = 0;
electro.Enemies.Add(brute); electro.Tick(.1f);
Check(electro.WallHealth[0] == 267 && brute.HP == 92 && Math.Abs(brute.X + 14.8f) < .001f, "level-three wall reflects brute slam without knockback");
Check(electro.Effects.Any(e => e.Kind == "arc"), "electrical arc effect");
var repairState = electroState.Copy(); repairState.Units[1] = 1;
var repair = new UndergroundBattleEngine(repairState); repair.WallHealth[0] = 250;
repair.Tick(8);
Check(repair.WallHealth[0] == 280 && repair.WireState[0] is MetroWireState.Construction or MetroWireState.Intact, "engineer repairs outer wall before laying wire");
repair.Tick(8); Check(repair.WireState[0] == MetroWireState.Intact && repair.WireHealth[0] == 100, "engineer finishes wire");
var wire = new UndergroundBattleEngine(new UndergroundCampaignState { Units = new int[6], Walls = new int[6] });
wire.WireX[0] = -20; wire.WireHealth[0] = 100; wire.WireState[0] = MetroWireState.Intact;
var crawler = Enemy(UndergroundUnitKind.Crawler, -20, 0); var heavy = Enemy(UndergroundUnitKind.Brute, -20, 0);
wire.Enemies.Add(crawler); wire.Enemies.Add(heavy); wire.Tick(.1f);
Check(wire.WireHealth[0] == 70, "wire loses five and twenty-five durability");
Check(Math.Abs(crawler.X - (-20 + 3.4f * .625f * .1f)) < .001f && Math.Abs(heavy.X - (-20 + 1.4f * .625f * .1f)) < .001f, "37.5 percent slowdown without wire damage to monsters");
Check(crawler.HP == 1000 && heavy.HP == 1000, "wire itself has no attack damage");
var flameState = electroState.Copy(); flameState.Units[2] = 1;
var flame = new UndergroundBattleEngine(flameState); float flameX = flame.Friends[0].X;
var first = Enemy(UndergroundUnitKind.Crawler, flameX - 1, 0); var second = Enemy(UndergroundUnitKind.Crawler, flameX - 2, 0); var behind = Enemy(UndergroundUnitKind.Crawler, flameX + 2.5f, 0);
flame.Enemies.AddRange(new[] { first, second, behind }); flame.Tick(.1f);
Check(first.HP == 997.5f && second.HP == 997.5f && behind.HP == 1000, "flamethrower forward area damage");
var garageState = campaignBattle.State.Copy(); garageState.Units = new int[6];
var garage = new UndergroundBattleEngine(garageState); var rail = garage.Friends.Single(); rail.HP = 1;
var killer = Enemy(UndergroundUnitKind.Brute, .5f, 1); killer.Cooldown = 0; garage.Enemies.Add(killer); garage.Tick(.1f);
Check(!garage.State.Railcar && garage.Quote(8.8f)?.Cost == 20, "destroyed railcar returns to garage");
var whole = new UndergroundBattleEngine(new UndergroundCampaignState());
var split = new UndergroundBattleEngine(new UndergroundCampaignState());
whole.Tick(70); for (int i = 0; i < 700; i++) split.Tick(.1f);
Check(whole.State.Waves == split.State.Waves && whole.PowerHealth == split.PowerHealth && whole.Friends.Select(f => (f.X, f.HP)).SequenceEqual(split.Friends.Select(f => (f.X, f.HP)))
    && whole.Enemies.Select(e => (e.Kind, e.X, e.HP)).SequenceEqual(split.Enemies.Select(e => (e.Kind, e.X, e.HP))), "deterministic fixed-step simulation across dt partitions");
var defeated = new UndergroundBattleEngine(new UndergroundCampaignState { Units = new int[6], Walls = new int[6] });
for (int i = 0; i < 3000 && !defeated.Emergency; i++) defeated.Tick(.1f);
Check(defeated.Emergency && defeated.PowerHealth == 120 && defeated.Enemies.Count == 0 && !defeated.WaveActive, "defeat immediate reset");
float defeatTime = defeated.Time;
defeated.Tick(1000); Check(defeated.Time == defeatTime && defeated.WaveTime == 45 && defeated.Quote(-4.2f) == null, "emergency freeze prevents defeat loop");
var retry = new UndergroundBattleEngine(defeated.State);
Check(!retry.Emergency && retry.PowerHealth == 120 && retry.WaveTime == 45 && retry.Enemies.Count == 0, "reentry after emergency checkpoint");
var highPowerState = electroState.Copy(); highPowerState.Walls = new int[6];
var highPowerDefeat = new UndergroundBattleEngine(highPowerState);
for (int i = 0; i < 6000 && !highPowerDefeat.Emergency; i++) highPowerDefeat.Tick(.1f);
Check(highPowerDefeat.Emergency && highPowerDefeat.PowerHealth == 320 && highPowerDefeat.State.Power == 3
    && highPowerDefeat.State.Destroyed == 1 && highPowerDefeat.Enemies.Count == 0, "defeat preserves upgraded strategic checkpoint and restores current level HP");

var store = new UndergroundStateStoreDocument();
store.Set(a, campaignBattle.State); store.Set(b, new UndergroundCampaignState());
string checkpoint = store.Encode();
Check(UndergroundStateStoreDocument.TryDecode(checkpoint, out var loaded), "checkpoint roundtrip");
Check(loaded.GetOrDefault(a).Victory && !loaded.GetOrDefault(b).Victory && loaded.GetOrDefault(Guid.NewGuid().ToString("D")).Power == 1, "campaign isolation");
var isolated = loaded.GetOrDefault(a); isolated.Walls[0] = 0;
Check(loaded.GetOrDefault(a).Walls[0] == 3, "checkpoint isolation by copy");
string validEntry = $"\"{a}\":{{\"p\":1,\"c\":0,\"n\":0,\"w\":[1,0,0,1,0,0],\"t\":[0,0,0,0],\"u\":[1,1,0,1,1,0],\"r\":0,\"b\":0,\"v\":0}}";
foreach (string bad in new[] { "", "[]", "{", new string(' ', 8193), "{\"invalid\":{}}", "{" + validEntry + "," + validEntry + "}",
    "{" + validEntry.Replace("\"p\":1", "\"p\":1,\"p\":1") + "}", "{" + validEntry.Replace("\"p\":1", "\"p\":4") + "}",
    "{" + validEntry.Replace("\"p\":1", "\"p\":1,\"extra\":0") + "}", "{" + validEntry.Replace(",\"v\":0", "") + "}",
    "{" + validEntry.Replace("[1,0,0,1,0,0]", "[1,0]") + "}", "{" + validEntry.Replace("\"c\":0", "\"c\":16") + "}",
    "{" + validEntry.Replace("\"r\":0", "\"r\":2") + "}", "{" + validEntry.Replace("\"b\":0", "\"b\":-1") + "}",
    "{" + validEntry.Replace("\"v\":0", "\"v\":1") + "}", "{" + validEntry.Replace("[1,1,0,1,1,0]", "[4,1,0,1,1,0]") + "}",
    "{" + validEntry.Replace(a, Guid.Empty.ToString("D")) + "}", "{" + validEntry + "," + validEntry.Replace(a, a.ToUpperInvariant()) + "}" })
    Check(!UndergroundStateStoreDocument.TryDecode(bad, out _), "invalid campaign checkpoint rejected");
var full = campaignBattle.State.Copy(); full.Waves = int.MaxValue; full.Units = new[] { 4, 2, 2, 4, 2, 2 };
for (int i = 0; i < 32; i++) store.Set(Guid.NewGuid().ToString("D"), full);
string packed = store.Encode();
Check(System.Text.Encoding.UTF8.GetByteCount(packed) < 8192 && UndergroundStateStoreDocument.TryDecode(packed, out _), "32 campaign checkpoint byte budget");
Check(!store.GetOrDefault(a).Victory && !store.GetOrDefault(b).Victory, "bounded document evicts old campaign");
var recent = new UndergroundStateStoreDocument(); string[] ids = Enumerable.Range(0, 33).Select(_ => Guid.NewGuid().ToString("D")).ToArray();
foreach (string id in ids.Take(32)) recent.Set(id, full);
recent.Set(ids[0], full); recent.Set(ids[32], full);
Check(recent.GetOrDefault(ids[0]).Victory && !recent.GetOrDefault(ids[1]).Victory && recent.GetOrDefault(ids[32]).Victory, "updated campaign remains newest when evicting");
Check(!UndergroundStateStoreDocument.TryDecode("{" + string.Join(',', Enumerable.Range(0, 33).Select(_ => validEntry.Replace(a, Guid.NewGuid().ToString("D")))) + "}", out _), "reject 33 campaigns");

// Verify embedded PNG identity, RGBA8 IHDR and real decoded transparency, including the brute hot-replacement contract.
var assets = new Dictionary<string, (int W, int H)>();
void Frames(string name, int w, int h, params string[] suffixes)
{ foreach (string suffix in suffixes) assets.Add(name + "_" + suffix + ".png", (w, h)); }
Check(UndergroundCampaignPolicy.PowerStationAsset(1) == "central_power_station" && UndergroundCampaignPolicy.PowerStationAsset(2) == "central_power_station_lv2" && UndergroundCampaignPolicy.PowerStationAsset(3) == "central_power_station_lv3", "power station tier sprite mapping");
Check(UndergroundCampaignPolicy.BlastWallAsset(1) == "blast_wall_lv1" && UndergroundCampaignPolicy.BlastWallAsset(2) == "blast_wall_lv2" && UndergroundCampaignPolicy.BlastWallAsset(3) == "blast_wall_lv3", "blast wall tier sprite mapping");
Check(UndergroundCampaignPolicy.SentryTurretAsset(1) == "sentry_turret_t1" && UndergroundCampaignPolicy.SentryTurretAsset(2) == "sentry_turret_t2", "sentry turret tier sprite mapping");
Frames("flamethrower", 32, 32, "idle", "walk0", "walk1", "fire0", "fire1");
Frames("crawler", 28, 20, "walk0", "walk1", "attack0");
Frames("boomer", 32, 32, "walk0", "walk1", "burst0");
Frames("armored_railcar", 96, 44, "idle", "move");
Frames("brute", 56, 48, "walk0", "walk1", "slam0", "slam1");
assets.Add("central_power_station_lv2.png", (128, 96));
assets.Add("central_power_station_lv3.png", (128, 96));
assets.Add("blast_wall_lv3.png", (64, 62));
assets.Add("sentry_turret_t2.png", (48, 40));
assets.Add("tunnel_rubble_pile.png", (56, 34));
assets.Add("supply_crate.png", (24, 20));
Check(assets.Count == 23, "batch two plus upgrade assets count");
int BigEndian(byte[] data, int offset) => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset, 4));
int Paeth(int a, int b, int c)
{
    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
    return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
}
foreach (var asset in assets)
{
    using var stream = typeof(UndergroundMetroPolicy).Assembly.GetManifestResourceStream("KingdomEnhancedMod.Underground." + asset.Key) ?? throw new Exception("missing " + asset.Key);
    using var buffer = new MemoryStream(); stream.CopyTo(buffer); byte[] png = buffer.ToArray();
    Check(png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), asset.Key + " PNG signature");
    Check(BigEndian(png, 16) == asset.Value.W && BigEndian(png, 20) == asset.Value.H && png[24] == 8 && png[25] == 6 && png[28] == 0, asset.Key + " RGBA8 dimensions");
    using var compressed = new MemoryStream();
    for (int offset = 8; offset + 12 <= png.Length;)
    {
        int len = BigEndian(png, offset);
        if (System.Text.Encoding.ASCII.GetString(png, offset + 4, 4) == "IDAT") compressed.Write(png, offset + 8, len);
        offset += 12 + len;
    }
    compressed.Position = 0;
    using var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionMode.Decompress);
    int stride = asset.Value.W * 4;
    byte[] scan = new byte[(stride + 1) * asset.Value.H]; zlib.ReadExactly(scan);
    bool transparent = false, opaque = false;
    byte[] previous = new byte[stride], current = new byte[stride];
    for (int y = 0; y < asset.Value.H; y++)
    {
        int start = y * (stride + 1), filter = scan[start];
        for (int x = 0; x < stride; x++)
        {
            int left = x >= 4 ? current[x - 4] : 0, up = previous[x], upperLeft = x >= 4 ? previous[x - 4] : 0;
            int predictor = filter switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) / 2, 4 => Paeth(left, up, upperLeft), _ => throw new Exception("invalid PNG filter") };
            current[x] = unchecked((byte)(scan[start + 1 + x] + predictor));
            if (x % 4 == 3) { transparent |= current[x] == 0; opaque |= current[x] == 255; }
        }
        (previous, current) = (current, previous);
    }
    Check(transparent && opaque, asset.Key + " actual alpha channel");
}
Console.WriteLine($"Underground M3b: {checks} total checks passed, 32 campaign bytes={System.Text.Encoding.UTF8.GetByteCount(packed)}, {assets.Count} assets validated.");
