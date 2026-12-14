using System.IO.Compression;
using System.Text;
using System.Text.Json;
using KingdomEnhancedMod;
using static KingdomEnhancedMod.PerIslandGemSupplyKind;

const int greece = 5;
const string guid = "01ab234567894abc8def012345678901";
const string shieldGuid = "ab123456-7890-4abc-8def-012345678901";
const string valid = """{"version":1,"campaigns":[{"slot":0,"guid":"01ab234567894abc8def012345678901","biome":5,"islands":[{"land":0,"mask":1}]}]}""";
var pointer = new IntPtr(11);
var island = new IntPtr(22);
var owner = new PerIslandGemOwner(pointer, 0, guid, greece, 0, 1);
int passed = 0, failed = 0;

Run("codec round trip, canonical ordering, both GUID formats", () =>
{
    Check(PerIslandGemSupplyCodec.TryParse(valid, out var doc) && doc.Campaigns[0].Islands[0] == 1);
    Check(PerIslandGemSupplyCodec.Serialize(doc) == valid);
    string inherited = valid.Replace(guid, shieldGuid);
    Check(PerIslandGemSupplyCodec.TryParse(inherited, out doc));
    Check(PerIslandGemSupplyCodec.Serialize(doc) == inherited);
    Check(new PerIslandGemSupplyState(null).StagedJson == """{"version":1,"campaigns":[]}""");
});

Run("codec rejects versions, unknown and duplicate fields, missing fields and damaged JSON", () =>
{
    foreach (string raw in new[] {
        "", "{", "[]", valid.Replace("\"version\":1", "\"version\":2"),
        valid.Replace("\"version\":1", "\"version\":\"1\""),
        valid.Replace("\"version\":1", "\"version\":1,\"version\":1"),
        valid.Replace("\"version\":1", "\"version\":1,\"extra\":0"),
        valid.Replace("\"slot\":0", "\"slot\":0,\"extra\":1"),
        valid.Replace("\"land\":0", "\"land\":0,\"extra\":1"),
        valid.Replace("\"biome\":5,", ""),
        valid.Replace(guid, "invalid"),
        valid.Replace("\"land\":0", "\"land\":-1"),
        valid.Replace("\"slot\":0", "\"slot\":-1"),
        new string(' ', PerIslandGemSupplyCodec.MaxBytes) + valid,
        valid.Replace("\"mask\":1", "\"mask\":0"),
        valid.Replace("\"mask\":1", "\"mask\":8"),
        valid.Replace("\"mask\":1", "\"mask\":-1")
    })
    {
        Check(!PerIslandGemSupplyCodec.TryParse(raw, out var rejected) && rejected == null);
        var state = new PerIslandGemSupplyState(raw);
        Check(!state.Ready && state.StagedJson == raw && !state.CanIssue(owner, HeavyShield));
    }
});

Run("codec rejects duplicate slot, duplicate GUID across formats and duplicate land", () =>
{
    string row = valid[(valid.IndexOf('[') + 1)..^2];
    foreach (string raw in new[] {
        """{"version":1,"campaigns":[""" + row + "," + row.Replace(guid, shieldGuid) + "]}",
        """{"version":1,"campaigns":[""" + row + "," + row.Replace("\"slot\":0", "\"slot\":1")
            .Replace(guid, Guid.Parse(guid).ToString("D")) + "]}",
        valid.Replace("""{"land":0,"mask":1}""", """{"land":0,"mask":1},{"land":0,"mask":2}""")
    }) Check(!PerIslandGemSupplyCodec.TryParse(raw, out _));
});

Run("64 KB limit and staged overflow keeps the prior valid save", () =>
{
    string prefix = """{"version":1,"campaigns":[{"slot":0,"guid":"01ab234567894abc8def012345678901","biome":5,"islands":[""";
    var rows = new List<string>();
    int length = prefix.Length + 4;
    for (int land = 1; ; land++)
    {
        string row = FormattableString.Invariant($"{{\"land\":{land},\"mask\":1}}");
        if (length + row.Length + 1 > PerIslandGemSupplyCodec.MaxBytes) break;
        length += row.Length + (rows.Count > 0 ? 1 : 0);
        rows.Add(row);
    }
    string big = prefix + string.Join(",", rows) + "]}]}";
    Check(PerIslandGemSupplyCodec.TryParse(big, out _));
    Check(PerIslandGemSupplyCodec.TryParse(big.PadRight(PerIslandGemSupplyCodec.MaxBytes), out _));
    Check(!PerIslandGemSupplyCodec.TryParse(big.PadRight(PerIslandGemSupplyCodec.MaxBytes + 1), out _));
    var state = new PerIslandGemSupplyState(big);
    var distant = owner with { Land = int.MaxValue };
    Check(state.RecordLive(distant, HeavyShield));
    var capture = state.BeginCapture(distant, island);
    state.Marker(capture, island);
    Check(!state.EndCapture(capture, distant, true, true));
    Check(state.StagedMask(guid, distant.Land) == 0 && state.StagedJson == big);
});

Run("Heavy Shield costs, all buildable biomes, Greek lands 0 to 9 only", () =>
{
    Check(PerIslandGemSupplyPolicy.Count(HeavyShield) == 2 && PerIslandGemSupplyPolicy.Amount(HeavyShield) == 4);
    foreach (int biome in new[] { 0, 1, 2, 3, 6 })
    {
        Check(Shield(biome, 0) && Shield(biome, 4));
        Check(!Shield(biome, -1));
    }
    for (int land = 0; land <= 14; land++) Check(Shield(greece, land) == (land <= 9));
    Check(!Shield(greece, int.MaxValue));
});

Run("Egypt extension island cabin does not issue a separate three-gem chest", () =>
{
    for (int land = 0; land < 10; land++)
    {
        Check(Berserker(6, land) == (land < 7));
        var egyptOwner = owner with { BiomeIndex = 6, Land = land };
        var state = new PerIslandGemSupplyState(null);
        Check(state.HasPotentialSupply(egyptOwner, true, false, greece, false, false, true) == (land < 7));
    }
});
Run("Heavy Shield rejects inactive config, non-authority, challenge, online and missing kingdom", () =>
{
    Check(!Shield(0, 0, shield: false));
    Check(!Shield(0, 0, enabled: false));
    Check(!Shield(0, 0, challenge: true));
    Check(!Shield(0, 0, online: true));
    Check(!Shield(0, 0, auth: false));
    Check(!Shield(0, 0, buildable: false));
});

Run("Berserker costs and independent eligibility in Classic, Shogun, Deadlands and Egypt", () =>
{
    Check(PerIslandGemSupplyPolicy.Count(BerserkerHermit) == 1 && PerIslandGemSupplyPolicy.Amount(BerserkerHermit) == 3);
    foreach (int biome in new[] { 0, 1, 2, 6 })
    {
        Check(!Shield(biome, 0, shield: false) && Berserker(biome, 0));
        Check(Berserker(biome, 4) && !Berserker(biome, 4, cabin: false));
        Check(!Berserker(biome, -1));
    }
    for (int land = 0; land <= 14; land++)
        Check(!Berserker(greece, land) && !Berserker(3, land));
    Check(!PerIslandGemSupplyPolicy.IsNonGreeceBerserkerBiome(6, 6));
    Check(!Berserker(0, 0, challenge: true) && !Berserker(0, 0, online: true)
        && !Berserker(0, 0, auth: false) && !Berserker(0, 0, enabled: false));
});

Run("old save gains Berserker first, then Heavy Shield, with independent durable bits", () =>
{
    var state = new PerIslandGemSupplyState(null);
    var classic = owner with { BiomeIndex = 0 };
    Check(state.RecordLive(classic, BerserkerHermit) && !state.HasStaged);
    Check(!state.CanIssue(classic, BerserkerHermit) && state.CanIssue(classic, HeavyShield));
    Commit(state, classic);
    Check(state.StagedMask(guid, 0) == 2);
    state = new PerIslandGemSupplyState(state.StagedJson);
    Check(!state.CanIssue(classic, BerserkerHermit) && state.RecordLive(classic, HeavyShield));
    Commit(state, classic);
    state = new PerIslandGemSupplyState(state.StagedJson);
    Check(state.StagedMask(guid, 0) == 3 && !state.CanIssue(classic, HeavyShield) && !state.CanIssue(classic, BerserkerHermit));
    Check(state.CanIssue(classic with { Land = 1 }, HeavyShield));
});

Run("both live kinds stage in one exact island capture", () =>
{
    var state = new PerIslandGemSupplyState(null);
    Check(state.RecordLive(owner, HeavyShield) && state.RecordLive(owner, BerserkerHermit));
    Check(state.StagedMask(guid, 0) == 0);
    Commit(state, owner);
    Check(state.StagedMask(guid, 0) == 3);
});

Run("Demolisher supply is one three-gem chest only on an eligible forest cabin island", () =>
{
    Check((int)DemolisherHermit == 3 && PerIslandGemSupplyPolicy.Bit(DemolisherHermit) == 4);
    Check(PerIslandGemSupplyPolicy.Count(DemolisherHermit) == 1 && PerIslandGemSupplyPolicy.Amount(DemolisherHermit) == 3);
    for (int biome = 0; biome <= 6; biome++)
    {
        foreach (int land in new[] { 0, 1, 14 })
            Check(PerIslandGemSupplyPolicy.IsDemolisherHermitEligible(true, false, false, true, biome, land, true)
                == (biome <= 3 && land >= 1));
    }
    Check(!PerIslandGemSupplyPolicy.IsDemolisherHermitEligible(false, false, false, true, 3, 1, true));
    Check(!PerIslandGemSupplyPolicy.IsDemolisherHermitEligible(true, true, false, true, 3, 1, true));
    Check(!PerIslandGemSupplyPolicy.IsDemolisherHermitEligible(true, false, true, true, 3, 1, true));
    Check(!PerIslandGemSupplyPolicy.IsDemolisherHermitEligible(true, false, false, false, 3, 1, true));
    var norse = owner with { BiomeIndex = 3, Land = 1 };
    var state = new PerIslandGemSupplyState(null);
    Check(!state.HasPotentialSupply(norse, true, false, greece, false, false, true));
    Check(state.HasPotentialSupply(norse, true, false, greece, false, false, true, hasDemolisherCabinOnLand: true));
});

Run("Demolisher issue adds bit four to each legacy mask and survives a reload", () =>
{
    var classic = owner with { BiomeIndex = 0, Land = 1 };
    for (int legacy = 0; legacy <= 3; legacy++)
    {
        string raw = legacy == 0 ? null : valid.Replace("\"biome\":5", "\"biome\":0")
            .Replace("\"land\":0,\"mask\":1", $"\"land\":1,\"mask\":{legacy}");
        var state = new PerIslandGemSupplyState(raw);
        Check(state.StagedMask(guid, 1) == legacy && state.RecordLive(classic, DemolisherHermit));
        Commit(state, classic);
        Check(!state.LiveMatches(classic, DemolisherHermit));
        var reloaded = new PerIslandGemSupplyState(state.StagedJson);
        Check(reloaded.Ready && reloaded.StagedMask(guid, 1) == (legacy | 4));
        Check(!reloaded.CanIssue(classic, DemolisherHermit));
        Check(reloaded.CanIssue(classic, HeavyShield) == ((legacy & 1) == 0));
        Check(reloaded.CanIssue(classic, BerserkerHermit) == ((legacy & 2) == 0));
    }
});

Run("exit without capture finalizer keeps no receipt and allows reissue", () =>
{
    var state = new PerIslandGemSupplyState(null);
    Check(state.RecordLive(owner, HeavyShield));
    var capture = state.BeginCapture(owner, island);
    state.Marker(capture, island);
    Check(!state.HasStaged && state.StagedMask(guid, 0) == 0);
    var reloaded = new PerIslandGemSupplyState(state.StagedJson);
    Check(reloaded.CanIssue(owner with { Scene = 2 }, HeavyShield));
});

Run("capture requires exact marker, owner, scene and normal complete return", () =>
{
    var state = new PerIslandGemSupplyState(null);
    Check(state.RecordLive(owner, HeavyShield));
    foreach (var scenario in new[] {
        (Marker: IntPtr.Zero, Current: owner, Normal: true, Complete: true),
        (Marker: new IntPtr(23), Current: owner, Normal: true, Complete: true),
        (Marker: island, Current: owner with { Land = 1 }, Normal: true, Complete: true),
        (Marker: island, Current: owner with { Scene = 2 }, Normal: true, Complete: true),
        (Marker: island, Current: owner with { Campaign = new IntPtr(15) }, Normal: true, Complete: true),
        (Marker: island, Current: owner, Normal: false, Complete: true),
        (Marker: island, Current: owner, Normal: true, Complete: false)
    })
    {
        var capture = state.BeginCapture(owner, island);
        state.Marker(capture, scenario.Marker);
        Check(!state.EndCapture(capture, scenario.Current, scenario.Normal, scenario.Complete));
        state.Marker(capture, island);
        Check(!state.EndCapture(capture, owner, true, true) && state.StagedMask(guid, 0) == 0);
    }
    Commit(state, owner);
});

Run("campaign slot compaction preserves surviving GUID and reused slot issues fresh rewards", () =>
{
    var state = new PerIslandGemSupplyState(valid);
    string shared = state.NewGuid(shieldGuid, Array.Empty<string>());
    Check(shared == shieldGuid);
    Check(state.NewGuid(guid, Array.Empty<string>()) != guid);
    Check(state.NewGuid(shieldGuid, new[] { Guid.Parse(shieldGuid).ToString("N") }) != shieldGuid);
    var other = new PerIslandGemOwner(new IntPtr(17), 1, shared, 0, 0, 2);
    Check(state.RecordLive(other, HeavyShield));
    Commit(state, other);
    Check(state.SyncCampaigns(new Dictionary<string, (int, int)> { [shared] = (0, 0) }));
    Check(state.SavedGuid(0, 0) == shared && state.StagedMask(shared, 0) == 1 && state.StagedMask(guid, 0) == 0);
    string newGuid = state.NewGuid(null, new[] { shared });
    Check(newGuid != guid && newGuid != shared && Guid.TryParseExact(newGuid, "N", out _));
    var created = owner with { Campaign = new IntPtr(18), Slot = 1, Guid = newGuid, Scene = 3 };
    Check(state.RecordLive(created, HeavyShield));
    Commit(state, created);
    Check(state.StagedMask(newGuid, 0) == 1 && state.StagedMask(shared, 0) == 1);
});

Run("slot deletion migrates an uncommitted batch before its immediate island save", () =>
{
    foreach (bool alreadyStaged in new[] { false, true })
    {
        var state = new PerIslandGemSupplyState(valid);
        var before = new PerIslandGemOwner(new IntPtr(17), 1, shieldGuid, 0, 0, 2);
        var pending = alreadyStaged ? BerserkerHermit : HeavyShield;
        if (alreadyStaged)
        {
            Check(state.RecordLive(before, HeavyShield));
            Commit(state, before);
        }
        Check(state.RecordLive(before, pending));
        Check(state.SyncCampaigns(new Dictionary<string, (int, int)> { [shieldGuid] = (0, 0) }));
        var after = before with { Slot = 0 };
        Check(!state.LiveMatches(before, pending) && state.LiveMatches(after, pending));
        Check(state.BeginCapture(before, island) == null && !state.CanIssue(after, pending));

        Commit(state, after);
        int expectedMask = alreadyStaged ? 3 : (int)HeavyShield;
        Check(state.StagedMask(shieldGuid, 0) == expectedMask && state.StagedMask(guid, 0) == 0);
        string first = state.StagedJson;
        Check(new PerIslandGemSupplyState(first).SavedGuid(0, 0) == shieldGuid);
        Commit(state, after);
        Check(state.StagedJson == first);
    }
});

Run("fresh nonzero island uses the verified slot and requires its exact marker pointer", () =>
{
    var newLand = owner with { Land = 3 };
    var state = new PerIslandGemSupplyState(null);
    Check(state.RecordLive(newLand, HeavyShield));
    Check(PerIslandGemSupplyPolicy.MatchesIslandLand(0, newLand.Land));
    Check(PerIslandGemSupplyPolicy.MatchesIslandLand(3, newLand.Land));
    Check(!PerIslandGemSupplyPolicy.MatchesIslandLand(4, newLand.Land));
    var capture = state.BeginCapture(newLand, island);
    state.Marker(capture, new IntPtr(23));
    Check(!state.EndCapture(capture, newLand, true, true));
    Commit(state, newLand);
    Check(state.StagedMask(guid, 3) == 1 && state.StagedMask(guid, 0) == 0);
});

Run("unload drops the unsaved kind and preserves the staged kind on the same island", () =>
{
    var state = new PerIslandGemSupplyState(valid);
    var shieldKey = new PerIslandGemBatchKey(guid, 0, HeavyShield);
    var hermitKey = new PerIslandGemBatchKey(guid, 0, BerserkerHermit);
    Check(state.RecordLive(owner, BerserkerHermit));
    Check(!state.CanIssue(owner, BerserkerHermit));
    var effects = new HashSet<PerIslandGemBatchKey> { shieldKey, hermitKey };
    state.ClearLive();
    effects.RemoveWhere(key => !state.IsStaged(key));
    Check(effects.SetEquals(new[] { shieldKey }));
    Check(state.CanIssue(owner with { Scene = 2 }, BerserkerHermit));
    Check(!state.CanIssue(owner with { Scene = 2 }, HeavyShield));
});

Run("cold catalog prunes missing or replaced slots and preserves matching campaigns", () =>
{
    var state = new PerIslandGemSupplyState(valid);
    var surviving = new PerIslandGemOwner(new IntPtr(31), 1, shieldGuid, 0, 0, 1);
    Check(state.RecordLive(surviving, BerserkerHermit));
    Commit(state, surviving);
    state = new PerIslandGemSupplyState(state.StagedJson);
    Check(state.SavedGuid(0, 6) == null && state.SavedGuid(1, 0) == shieldGuid);
    Check(state.SyncCampaigns(new Dictionary<string, (int, int)> { [shieldGuid] = (1, 0) }));
    Check(state.Ready && state.StagedMask(guid, 0) == 0 && state.StagedMask(shieldGuid, 0) == 2);
});

Run("biome replacement retires the previous GUID and its staged rewards", () =>
{
    var state = new PerIslandGemSupplyState(valid);
    Check(!state.SavedBiomeChanged(guid, greece) && state.SavedBiomeChanged(guid, 6));
    Check(!state.SyncCampaigns(new Dictionary<string, (int, int)> { [guid] = (0, 6) }));
    Check(state.StagedMask(guid, 0) == 1);
    string fresh = state.NewGuid(null, new[] { guid });
    Check(state.SyncCampaigns(new Dictionary<string, (int, int)> { [fresh] = (0, 6) }));
    var replacement = owner with { Guid = fresh, BiomeIndex = 6 };
    Check(fresh != guid && state.StagedMask(guid, 0) == 0 && state.CanIssue(replacement, HeavyShield));
    Check(state.RecordLive(replacement, BerserkerHermit));
    Commit(state, replacement);
    Check(state.StagedMask(fresh, 0) == 2 && state.SavedGuid(0, 6) == fresh);
});

Run("border readiness waits only for enabled and unissued supplies on eligible islands", () =>
{
    var state = new PerIslandGemSupplyState(valid);
    bool Potential(PerIslandGemOwner candidate, bool enabled = true, bool shield = true)
        => state.HasPotentialSupply(candidate, enabled, shield, greece, isOnline: false, isChallenge: false, hasWorldAuth: true);
    Check(!Potential(owner));
    Check(Potential(owner with { Land = 9 }));
    for (int land = 10; land <= 14; land++)
        Check(!Potential(owner with { Land = land }));
    var classic = owner with { Guid = shieldGuid, Slot = 1, BiomeIndex = 0 };
    Check(Potential(classic, shield: false));
    Check(!Potential(classic, enabled: false));
    Check(state.RecordLive(classic, BerserkerHermit));
    Check(!Potential(classic, shield: false));
    Check(Potential(classic));
    Commit(state, classic);
    Check(!Potential(classic, shield: false));
});

Run("tracking existing supply and issuing new supply use separate authority rules", () =>
{
    var state = new PerIslandGemSupplyState(null);
    var classic = owner with { BiomeIndex = 0 };
    foreach (var scenario in new[]
    {
        (Online: false, Challenge: false, Auth: true, Track: true, Issue: true),
        (Online: true, Challenge: false, Auth: true, Track: true, Issue: false),
        (Online: true, Challenge: false, Auth: false, Track: false, Issue: false),
        (Online: false, Challenge: false, Auth: false, Track: false, Issue: false),
        (Online: false, Challenge: true, Auth: true, Track: false, Issue: false),
        (Online: true, Challenge: true, Auth: true, Track: false, Issue: false)
    })
    {
        Check(PerIslandGemSupplyPolicy.CanTrackExistingSupply(scenario.Challenge, scenario.Auth) == scenario.Track);
        Check(state.HasPotentialSupply(classic, true, true, greece, scenario.Online, scenario.Challenge, scenario.Auth) == scenario.Issue);
        Check(state.HasPotentialSupply(classic, true, false, greece, scenario.Online, scenario.Challenge, scenario.Auth) == scenario.Issue);
        Check(Shield(0, 0, challenge: scenario.Challenge, online: scenario.Online, auth: scenario.Auth) == scenario.Issue);
        Check(Berserker(0, 0, challenge: scenario.Challenge, online: scenario.Online, auth: scenario.Auth) == scenario.Issue);
    }
});

Run("canonical chest names distinguish kind, GUID, land, batch and index", () =>
{
    foreach (var example in new[] { (guid, HeavyShield, 0), (shieldGuid, HeavyShield, 1),
        (guid, BerserkerHermit, 0), (guid, DemolisherHermit, 0) })
    {
        string name = PerIslandGemSupplyPolicy.ChestName(example.Item1, 12, example.Item2, example.Item3);
        Check(PerIslandGemSupplyPolicy.TryParseChestName(name, out string id, out int land, out var kind, out int index)
            && id == example.Item1 && land == 12 && kind == example.Item2 && index == example.Item3);
    }
    string canonical = PerIslandGemSupplyPolicy.NamePrefix + guid + "/0/shield/1/0";
    foreach (string name in new[]
    {
        null, canonical + "/", canonical.Replace("/shield/", "/berserker/") + "1",
        canonical.Replace("/shield/", "/Shield/"), canonical.Replace("/0/shield", "/00/shield"),
        canonical.Replace("/0/shield", "/-1/shield"), canonical.Replace("/0/shield", "/+1/shield"),
        canonical.Replace("/1/0", "/2/0"), canonical.Replace("/1/0", "/1/2"),
        canonical.Replace("/1/0", "/1/01"), canonical.Replace(guid, guid.ToUpperInvariant()),
        canonical.Replace(guid, "00000000000000000000000000000000"),
        canonical.Replace("KEM.PerIslandModGems.v1/", "KEM.MountIslandGems.v1/")
    }) Check(!PerIslandGemSupplyPolicy.TryParseChestName(name, out _, out _, out _, out _));
    Check(!PerIslandGemSupplyPolicy.TryParseChestName(PerIslandGemSupplyPolicy.NamePrefix + guid + "/0/berserker/1/1",
        out _, out _, out _, out _));
    Check(PerIslandGemSupplyPolicy.ChestName(guid, 1, DemolisherHermit, 0)
        == PerIslandGemSupplyPolicy.NamePrefix + guid + "/1/demolisher/1/0");
    Check(!PerIslandGemSupplyPolicy.TryParseChestName(PerIslandGemSupplyPolicy.NamePrefix + guid + "/1/demolisher/1/1",
        out _, out _, out _, out _));
});

string boxName = PerIslandGemSupplyPolicy.ChestName(guid, 0, HeavyShield, 0);
string rowJson = JsonSerializer.Serialize(new { name = boxName, uniqueID = "gem-1", prefabPath = "Gem", localPosition = new { x = 20, y = 2 } });
var proofs = new[] { new PerIslandGemNativePayload.IslandProof(0, 0, new[] { rowJson }) };

Run("online host saves remaining and empty supply chests without counting them on the map", () =>
{
    var state = new PerIslandGemSupplyState(valid);
    Check(PerIslandGemSupplyPolicy.CanTrackExistingSupply(isChallenge: false, hasWorldAuth: true));
    Check(!state.HasPotentialSupply(owner with { Land = 1 }, true, true, greece,
        isOnline: true, isChallenge: false, hasWorldAuth: true));

    string secondName = PerIslandGemSupplyPolicy.ChestName(guid, 0, HeavyShield, 1);
    string secondRow = JsonSerializer.Serialize(new { name = secondName, uniqueID = "gem-2", prefabPath = "Gem" });
    const string vanilla = "Native gems";
    const string vanillaRow = """{"name":"Native gems","uniqueID":"native"}""";
    var mapChests = new HashSet<string>(StringComparer.Ordinal) { vanilla, boxName, secondName };
    var persisted = new Dictionary<string, string> { [boxName] = rowJson, [secondName] = secondRow };
    // Model native Awake populating the local map collection independently of native save rows.
    Check(mapChests.RemoveWhere(PerIslandGemSupplyPolicy.IsSupplyChestName) == 2);
    Check(mapChests.SetEquals(new[] { vanilla }) && persisted.Count == 2);
    var initialProof = new[] { new PerIslandGemNativePayload.IslandProof(0, 0, persisted.Values.ToArray()) };
    Check(VerifyRows(initialProof));

    foreach (string opened in new[] { boxName, secondName })
    {
        var previousProof = new[] { new PerIslandGemNativePayload.IslandProof(0, 0, persisted.Values.ToArray()) };
        int iteratorState = 1;
        var drain = new PerIslandGemDrain();
        Check(drain.AfterMove(0, () => iteratorState, () => { iteratorState++; return true; }) && drain.Complete);
        Check(persisted.Remove(opened));
        Check(!mapChests.Remove(opened) && mapChests.SetEquals(new[] { vanilla }));
        Check(!VerifyRows(previousProof));

        Commit(state, owner);
        Check(state.StagedJson == valid && state.StagedMask(guid, 0) == (int)HeavyShield);
        var updatedProof = new[] { new PerIslandGemNativePayload.IslandProof(0, 0, persisted.Values.ToArray()) };
        Check(VerifyRows(updatedProof));
    }
    Check(persisted.Count == 0);

    bool VerifyRows(PerIslandGemNativePayload.IslandProof[] expected)
        => PerIslandGemNativePayload.Verify(Payload(state.StagedJson, string.Join(",", persisted.Values.Append(vanillaRow))),
            owner.Slot, state.StagedJson, expected, out _);
});

Run("native gzip verifies exact prefs and protected object rows", () =>
{
    Check(PerIslandGemNativePayload.Verify(Payload(valid, rowJson), 0, valid, proofs, out string reason) && reason == null);
    string other = """{"name":"Native gems","uniqueID":"native"}""";
    Check(PerIslandGemNativePayload.Verify(Payload(valid, rowJson + "," + other), 0, valid, proofs, out _));
    Check(PerIslandGemNativePayload.Verify(Payload(valid, ""), 0, valid,
        new[] { new PerIslandGemNativePayload.IslandProof(0, 0, Array.Empty<string>()) }, out _));
});

Run("restarting an island preserves its receipt and accepts consecutive saves with no supply rows", () =>
{
    var state = new PerIslandGemSupplyState(null);
    var islandOwner = owner with { Land = 3 };
    Check(state.RecordLive(islandOwner, HeavyShield));
    Commit(state, islandOwner);
    string staged = state.StagedJson;
    string unopened = JsonSerializer.Serialize(new
    {
        name = PerIslandGemSupplyPolicy.ChestName(guid, islandOwner.Land, HeavyShield, 0), uniqueID = "unopened"
    });
    string oldCampaign = "{\"_islands\":[null,null,null,{\"objects\":[" + unopened + "]}]}";
    var oldProof = new[] { new PerIslandGemNativePayload.IslandProof(0, 3, new[] { unopened }) };
    Check(PerIslandGemNativePayload.Verify(PayloadForCampaign(staged, oldCampaign), 0, staged, oldProof, out _));

    Check(state.RecordLive(islandOwner, BerserkerHermit));
    state.ClearLive(); // The original delete drops scene receipts while preserving the staged mask.
    Check(state.CanIssue(islandOwner, BerserkerHermit) && !state.CanIssue(islandOwner, HeavyShield));
    var noRows = new[] { new PerIslandGemNativePayload.IslandProof(0, 3, Array.Empty<string>(), AllowMissingIsland: true) };
    foreach (string campaign in new[]
    {
        "{}", """{"_islands":null}""", """{"_islands":[null]}""", """{"_islands":[null,null,null,null]}""",
        """{"_islands":[null,null,null,{}]}""", """{"_islands":[null,null,null,{"objects":null}]}""",
        """{"_islands":[null,null,null,{"objects":[]}]}""",
        """{"_islands":[null,null,null,{"objects":[{"name":"Vanilla"}]}]}"""
    })
    {
        var save = PayloadForCampaign(staged, campaign);
        Check(PerIslandGemNativePayload.Verify(save, 0, staged, noRows, out _));
        Check(!PerIslandGemNativePayload.Verify(save, 0, staged, oldProof, out _));
    }
    var nextOwner = islandOwner with { Scene = 2 };
    state = new PerIslandGemSupplyState(staged);
    Commit(state, nextOwner);
    Check(state.StagedJson == staged && !state.CanIssue(nextOwner, HeavyShield));
    var loadedSave = PayloadForCampaign(staged, """{"_islands":[null,null,null,{"objects":[]}]}""");
    Check(PerIslandGemNativePayload.Verify(loadedSave, 0, staged,
        new[] { new PerIslandGemNativePayload.IslandProof(0, 3, Array.Empty<string>()) }, out _));

    foreach (string invalid in new[]
    {
        oldCampaign, """{"_islands":[null,null,null,{"objects":[{"name":"KEM.PerIslandModGems.v1/orphan"}]}]}""",
        """{"_islands":[null,null,null,{"objects":{}}]}""", """{"_islands":{}}""", "null"
    }) Check(!PerIslandGemNativePayload.Verify(PayloadForCampaign(staged, invalid), 0, staged, noRows, out _));
    Check(!PerIslandGemNativePayload.Verify(PayloadForCampaign(staged, "{}"), 0, staged,
        new[] { oldProof[0] with { AllowMissingIsland = true } }, out _));
});

Run("native writer rejects modified prefs, object rows, duplicate keys, wrong slot and truncated gzip", () =>
{
    byte[] okay = Payload(valid, rowJson);
    foreach (byte[] bytes in new[]
    {
        Payload(null, rowJson), Payload(valid + " ", rowJson), Payload(valid, ""),
        Payload(valid, rowJson.Replace("\"y\":2", "\"y\":3")),
        Payload(valid, rowJson.Replace("gem-1", "gem-2")), Payload(valid, rowJson + "," + rowJson),
        Payload(valid, rowJson.Replace("\"y\":2", "\"y\":3,\"y\":2")),
        Payload(valid, rowJson, duplicatePrefs: true), Payload(valid, rowJson, slot: -1),
        okay[..^2], Encoding.UTF8.GetBytes("{}")
    }) Check(!PerIslandGemNativePayload.Verify(bytes, 0, valid, proofs, out _));
});

Run("outside walls selects opposite forest sides at required clearances", () =>
{
    var input = Placement();
    input.Obstacles = new[] {
        new PerIslandGemObstacle(-32, -30), new PerIslandGemObstacle(30, 32),
        new PerIslandGemObstacle(-68, -62), new PerIslandGemObstacle(64, 68),
        new PerIslandGemObstacle(-115, -112)
    };
    input.Portals = new[] { -101f, 100f };
    input.Players = new[] { -45f, 46f };
    input.Trees = new[] { -58f, 60f };
    Check(PerIslandGemPlacementPlanner.TrySelect(input, x => Math.Abs(x) % 2 == 0, out var positions));
    Check(positions.Any(x => x <= -38f) && positions.Any(x => x >= 38f));
    CheckSafe(input, positions);
    foreach (float x in positions) Check(Math.Abs(x) % 2 == 0);
});

Run("same island Berserker placement avoids both current shield boxes", () =>
{
    var input = Placement();
    Check(PerIslandGemPlacementPlanner.TrySelect(input, _ => true, out var shieldBoxes));
    input.Count = 1;
    input.ExistingXs = shieldBoxes;
    Check(PerIslandGemPlacementPlanner.TrySelect(input, _ => true, out var hermitBox));
    CheckSafe(input, hermitBox);
});

Run("Tier 1 fits two boxes on the only usable side", () =>
{
    var input = Placement();
    Check(PerIslandGemPlacementPlanner.TrySelect(input, x => x < -40f, out var positions));
    Check(positions.All(x => x < -40f));
    CheckSafe(input, positions);
});

Run("Tier 2 falls back inside old coastal walls and keeps an available outer box", () =>
{
    var input = Placement();
    input.KingdomLeftX = -117f;
    input.KingdomRightX = 117f;
    input.Portals = new[] { -105f, 105f };
    input.Obstacles = new[] { new PerIslandGemObstacle(-20f, 20f) };
    Check(PerIslandGemPlacementPlanner.TrySelect(input, x => Math.Abs(x) <= 85f, out var positions));
    Check(positions.All(x => Math.Abs(x) >= 84f));
    CheckSafe(input, positions);
    input.KingdomLeftX = -100f;
    input.Portals = Array.Empty<float>();
    Check(PerIslandGemPlacementPlanner.TrySelect(input, x => x is -112f or 48f, out var mixed));
    Check(mixed.Contains(-112f) && mixed.Contains(48f));
    CheckSafe(input, mixed);
});

Run("Tier 2 finds a full pair when a preferred forest point blocks both interior endpoints", () =>
{
    var input = Placement();
    input.KingdomLeftX = -120f;
    input.KingdomRightX = 31f;
    Check(PerIslandGemPlacementPlanner.TrySelect(input, x => x is 35f or 39f or 43f, out var positions));
    CheckSafe(input, positions);
});

Run("occupied, unstandable or single-point island rejects the entire batch", () =>
{
    var input = Placement();
    Check(!PerIslandGemPlacementPlanner.TrySelect(input, _ => false, out var noGround) && noGround.Length == 0);
    Check(!PerIslandGemPlacementPlanner.TrySelect(input, x => x == -40f, out var onePoint) && onePoint.Length == 0);
    input.Obstacles = new[] { new PerIslandGemObstacle(-130, 130) };
    Check(!PerIslandGemPlacementPlanner.TrySelect(input, _ => throw new InvalidOperationException("obstacle must win"),
        out var blocked) && blocked.Length == 0);
});

Run("native drain finishes drops and leaves fade; reentry cannot run another drain", () =>
{
    var guard = new PerIslandGemDrain();
    int native = 1, calls = 0;
    bool result = guard.AfterMove(0, () => native, () =>
    {
        calls++;
        int prior = native;
        native++;
        return guard.AfterMove(prior, () => native, () => throw new InvalidOperationException("nested drain"));
    });
    Check(result && guard.Complete && !guard.Unknown && native == 3 && calls == 2);
    Check(!guard.AfterMove(3, () => -1, () => throw new InvalidOperationException("replayed drain"), false));
});

Run("drain latches iterator exception, unexpected state, skipped move and step limit", () =>
{
    var threw = new PerIslandGemDrain();
    threw.AfterMove(0, () => 1, () => throw new InvalidOperationException("native failed"));
    Check(threw.Unknown && !threw.Complete);
    var unknown = new PerIslandGemDrain();
    unknown.AfterMove(0, () => 10, () => true);
    Check(unknown.Unknown && !unknown.Complete);
    var skipped = new PerIslandGemDrain();
    skipped.AfterMove(0, () => 1, () => false, false);
    Check(skipped.Unknown);
    var stuck = new PerIslandGemDrain();
    int calls = 0;
    stuck.AfterMove(0, () => 1, () => { calls++; return true; });
    Check(stuck.Unknown && calls == 16);
});

Run("income scaling opens the native drop loop for both exact payouts", () =>
{
    foreach (int amount in new[] { 3, 4 })
    {
        foreach (float multiplier in new[] { 0.125f, 0.25f, 0.5f, 1f, 1.25f, 2f, 1f / 32768f })
        {
            Check(PerIslandGemDrain.TrySpillSeed(amount, multiplier, out int seed));
            Check(MathF.Round(seed * multiplier) >= 2f);
            int nativeDrops = 1;
            int nativeRemaining = multiplier != 1f ? amount - 1 : (int)MathF.Round(seed) - 1;
            Check(nativeDrops + nativeRemaining == amount);
            if (MathF.Round(amount * multiplier) >= 2f) Check(seed == amount);
        }
        foreach (float multiplier in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, float.Epsilon, float.MaxValue })
            Check(!PerIslandGemDrain.TrySpillSeed(amount, multiplier, out _));
    }
});

Console.WriteLine($"RESULT {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

bool Shield(int biome, int land, bool enabled = true, bool shield = true, bool challenge = false,
    bool online = false, bool auth = true, bool buildable = true)
    => PerIslandGemSupplyPolicy.IsHeavyShieldEligible(enabled, shield, challenge, online, auth, biome, greece, land, buildable);

bool Berserker(int biome, int land, bool enabled = true, bool cabin = true, bool challenge = false,
    bool online = false, bool auth = true)
    => PerIslandGemSupplyPolicy.IsBerserkerHermitEligible(enabled, challenge, online, auth, biome, greece, land, cabin);

void Commit(PerIslandGemSupplyState state, PerIslandGemOwner current)
{
    var capture = state.BeginCapture(current, island);
    Check(capture != null);
    state.Marker(capture, island);
    Check(state.EndCapture(capture, current, true, true));
}

static PerIslandGemPlacementInput Placement() => new()
{
    GroundMinX = -130f, GroundMaxX = 130f, CampfireX = 0f, KingdomLeftX = -30f, KingdomRightX = 30f, Count = 2, Seed = 42
};

static void CheckSafe(PerIslandGemPlacementInput input, float[] positions)
{
    Check(positions.Length == input.Count);
    foreach (float x in positions)
    {
        Check(x >= input.GroundMinX + 14f && x <= input.GroundMaxX - 14f);
        Check(input.Obstacles.All(obstacle => Math.Max(obstacle.MinX - x, x - obstacle.MaxX) >= 4.5f));
        Check(input.Portals.All(portal => Math.Abs(x - portal) >= 12f));
        Check(input.Players.All(player => Math.Abs(x - player) >= 5f));
        Check(input.ExistingXs.All(other => Math.Abs(x - other) >= 8f));
    }
    if (positions.Length == 2) Check(Math.Abs(positions[0] - positions[1]) >= 8f);
}

static byte[] Payload(string raw, string rows, int slot = 0, bool duplicatePrefs = false)
    => PayloadForCampaign(raw, "{\"_islands\":[{\"objects\":[" + rows + "]}]}", slot, duplicatePrefs);

static byte[] PayloadForCampaign(string raw, string campaign, int slot = 0, bool duplicatePrefs = false)
{
    string entry = raw == null ? "" : JsonSerializer.Serialize(new { key = PerIslandGemSupplyPolicy.PrefsKey, val = raw });
    if (duplicatePrefs) entry += "," + entry;
    string json = "{\"_currentCampaign\":" + slot + ",\"campaigns\":[" + campaign
        + "],\"prefs\":{\"srzEntries\":[" + entry + "]}}";
    using var output = new MemoryStream();
    using (var gzip = new GZipStream(output, CompressionMode.Compress)) gzip.Write(Encoding.UTF8.GetBytes(json));
    return output.ToArray();
}

void Run(string name, Action test)
{
    try { test(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception error) { failed++; Console.WriteLine("FAIL " + name + " " + error); }
}

static void Check(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(ok))] string expression = null)
{
    if (!ok) throw new InvalidOperationException(expression);
}
