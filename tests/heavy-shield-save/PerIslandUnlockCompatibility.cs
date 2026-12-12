using System.Text.Json.Nodes;
using KingdomEnhancedMod;

internal static class PerIslandUnlockCompatibility
{
    private const string CampaignGuid = "11111111-1111-4111-8111-111111111111";
    private const string Mold = "22222222-2222-4222-8222-222222222222";
    private const string Left = "33333333-3333-4333-8333-333333333333";
    private const string Right = "44444444-4444-4444-8444-444444444444";
    private const string SecondaryMold = "1d2c71d8-a713-574a-946b-ca28261e669e";
    private const string ZeroGuid = "00000000-0000-0000-0000-000000000000";
    private static int checks;

    internal static void Run()
    {
        checks = 0;
        RoundtripAndRejectInvalidV6();
        MigrateLegacyVersions();
        Console.WriteLine($"PASS per-island unlock codec compatibility: {checks} checks");
    }

    private static void RoundtripAndRejectInvalidV6()
    {
        var campaign = new HeavyShieldSavedCampaign { Guid = CampaignGuid };
        var a = Island(0, 0);
        (a.MoldReceipt, a.LeftExtraReceipt, a.RightExtraReceipt) = (Mold, Left, Right);
        var b = Island(0, 1);
        var c = Island(0, 2);
        c.MoldReceipt = HeavyShieldSaveCodec.NewGuid();
        campaign.Islands.AddRange(new[] { a, b, c });
        var doc = new HeavyShieldSaveDocument { Campaigns = { campaign } };

        string json = Serialize(doc);
        var parsed = Parse(json);
        var islands = parsed.Campaigns.Single().Islands;
        Check(parsed.Version == 6 && Receipts(islands[0]) == (Mold, Left, Right)
            && Receipts(islands[1]) == (null, null, null)
            && Receipts(islands[2]) == (c.MoldReceipt, null, null), "independent v6 island rights");
        AssertCampaignFieldsOmitted(json);
        Check(Serialize(parsed) == json, "v6 roundtrip is byte-identical");

        foreach (string field in new[] { "moldReceipt", "leftExtraReceipt", "rightExtraReceipt" })
        {
            var wire = JsonNode.Parse(json);
            wire["campaigns"][0][field] = HeavyShieldSaveCodec.NewGuid();
            Reject(wire.ToJsonString(), "entitlement", "v6 rejects campaign " + field);

            var zero = JsonNode.Parse(json);
            zero["campaigns"][0]["islands"][0][field] = ZeroGuid;
            Reject(zero.ToJsonString(), "entitlement", "v6 rejects zero island " + field);
        }

        string cMold = c.MoldReceipt;
        c.MoldReceipt = a.MoldReceipt;
        RejectEntitlements(doc, "duplicate across islands");
        c.MoldReceipt = cMold;
        var second = new HeavyShieldSavedCampaign { Slot = 1, Guid = HeavyShieldSaveCodec.NewGuid() };
        var secondIsland = Island(0, 0);
        secondIsland.MoldReceipt = a.MoldReceipt;
        second.Islands.Add(secondIsland);
        doc.Campaigns.Add(second);
        RejectEntitlements(doc, "duplicate across campaigns");
        secondIsland.MoldReceipt = HeavyShieldSaveCodec.NewGuid();
        secondIsland.Claims.Add(Claim(HeavyShieldQuota.Side.Right, a.LeftExtraReceipt));
        Reject(Wire(doc), "claim", "claim cannot reuse an entitlement from a different campaign");

        doc.Campaigns.Remove(second);
        b.LeftExtraReceipt = HeavyShieldSaveCodec.NewGuid();
        RejectEntitlements(doc, "left extra requires local mold");
        b.LeftExtraReceipt = null;
        b.RightExtraReceipt = HeavyShieldSaveCodec.NewGuid();
        RejectEntitlements(doc, "right extra requires local mold");
        b.RightExtraReceipt = null;
        b.Claims.Add(Claim(HeavyShieldQuota.Side.Left));
        Reject(Wire(doc), "quota", "claim requires local mold");
        b.Claims.Clear();
        foreach (var side in new[] { HeavyShieldQuota.Side.Left, HeavyShieldQuota.Side.Right })
        {
            c.Claims.Add(Claim(side));
            c.Claims.Add(Claim(side));
            Reject(Wire(doc), "quota", $"other island's extra cannot fund a second {side} claim");
            c.Claims.Clear();
        }
    }

    private static void MigrateLegacyVersions()
    {
        // Expected strings fix the digest input, version/variant bits and network byte order.
        var expected = new Dictionary<(int, int), (string, string, string)>
        {
            [(0, 3)] = (Mold, Left, Right),
            [(0, 9)] = (SecondaryMold, "b2bfa66d-dc73-5b78-beaa-d7abc4f57cc6", "62cf93f6-c2d8-584e-bfab-a2f54a0ed2c1"),
            [(1, 0)] = ("1c07f8d7-26ce-5644-8143-5ca6f1a65ce2", "9157c51c-7339-5d4b-9e12-b111fa84b14e",
                "5997ef38-9f18-5c75-bc3c-89a54af0369f"),
        };
        for (int version = 1; version <= 5; version++)
        {
            var campaign = new HeavyShieldSavedCampaign { Guid = CampaignGuid };
            var doc = new HeavyShieldSaveDocument { Version = version, Campaigns = { campaign } };
            Check(Parse(Serialize(doc)).Campaigns.Single().Islands.Count == 0, $"v{version} unpaid empty campaign");
            (campaign.MoldReceipt, campaign.LeftExtraReceipt, campaign.RightExtraReceipt) = (Mold, Left, Right);
            RejectEntitlements(doc, $"v{version} paid campaign without island");
            var primary = Island(0, 3);
            var secondary = Island(0, 9);
            var otherChallenge = Island(1, 0);
            campaign.Islands.AddRange(new[] { otherChallenge, secondary, primary });
            var spoof = JsonNode.Parse(Serialize(doc));
            foreach (string field in new[] { "moldReceipt", "leftExtraReceipt", "rightExtraReceipt" })
            {
                var row = spoof["campaigns"][0]["islands"][0].AsObject();
                row[field] = HeavyShieldSaveCodec.NewGuid();
                Reject(spoof.ToJsonString(), "entitlement", $"v{version} rejects island {field}");
                row.Remove(field);

                var zero = JsonNode.Parse(Serialize(doc));
                zero["campaigns"][0][field] = ZeroGuid;
                Reject(zero.ToJsonString(), "entitlement", $"v{version} multi-island rejects zero campaign {field}");
            }

            foreach (bool reversed in new[] { false, true })
            {
                if (reversed) campaign.Islands.Reverse();
                var migrated = Parse(Serialize(doc));
                Check(migrated.Version == 6, $"v{version} upgraded");
                foreach (var island in migrated.Campaigns.Single().Islands)
                    Check(Receipts(island) == expected[(island.Challenge, island.Land)],
                        $"v{version} deterministic receipts for ({island.Challenge}, {island.Land}), reversed={reversed}");
                string json = Serialize(migrated);
                AssertCampaignFieldsOmitted(json);
                Check(Serialize(Parse(json)) == json, $"v{version} migration is idempotent");
            }

            campaign.LeftExtraReceipt = campaign.RightExtraReceipt = null;
            Check(Parse(Serialize(doc)).Campaigns.Single().Islands.All(i =>
                i.MoldReceipt != null && i.LeftExtraReceipt == null && i.RightExtraReceipt == null),
                $"v{version} mold-only campaign has no extras after migration");
            campaign.Islands.Reverse(); // Secondary is visited before the primary claim.
            primary.Claims.Add(Claim(HeavyShieldQuota.Side.Left, SecondaryMold));
            Reject(Serialize(doc), "claim", $"v{version} revalidates collisions introduced by migration");
        }
    }

    private static HeavyShieldSavedIsland Island(int challenge, int land)
        => new() { Challenge = challenge, Land = land, SnapshotHash = new string('a', 64) };

    private static HeavyShieldSavedClaim Claim(HeavyShieldQuota.Side side, string receipt = null)
        => new() { Side = side, Receipt = receipt ?? HeavyShieldSaveCodec.NewGuid(),
            Phase = HeavyShieldSavedClaimPhase.Soldier, NativeId = "native-soldier", Durability = 1 };

    private static (string, string, string) Receipts(HeavyShieldSavedIsland island)
        => (island.MoldReceipt, island.LeftExtraReceipt, island.RightExtraReceipt);

    private static string Wire(HeavyShieldSaveDocument doc)
        => System.Text.Json.JsonSerializer.Serialize(doc, new System.Text.Json.JsonSerializerOptions
            { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });

    private static void RejectEntitlements(HeavyShieldSaveDocument doc, string label)
        => Reject(Wire(doc), "entitlement", label);

    private static void Reject(string json, string reason, string label)
        => Check(!HeavyShieldSaveCodec.TryParse(json, out var doc, out var actual)
            && doc == null && reason == actual, $"{label} ({actual})");

    private static string Serialize(HeavyShieldSaveDocument doc)
    {
        Check(HeavyShieldSaveCodec.TrySerialize(doc, out var json, out var reason), "serialize: " + reason);
        return json;
    }

    private static HeavyShieldSaveDocument Parse(string json)
    {
        Check(HeavyShieldSaveCodec.TryParse(json, out var doc, out var reason), "parse: " + reason);
        return doc;
    }

    private static void AssertCampaignFieldsOmitted(string json)
    {
        var campaign = JsonNode.Parse(json)["campaigns"][0].AsObject();
        Check(!campaign.ContainsKey("moldReceipt") && !campaign.ContainsKey("leftExtraReceipt")
            && !campaign.ContainsKey("rightExtraReceipt"), "v6 JSON omits campaign entitlements");
    }

    private static void Check(bool ok, string label)
    {
        checks++;
        if (!ok) throw new Exception("per-island save: " + label);
    }
}
