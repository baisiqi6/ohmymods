using System.Buffers.Binary;
using System.Text.Json;
using System.Text.RegularExpressions;
using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.EgyptKnightSquiresPolicy;
using Sync = KingdomEnhancedMod.EgyptKnightSquiresSync;

int checks = 0;

void Check(bool condition, string description)
{
    checks++;
    if (!condition) throw new InvalidOperationException(description);
}

void CheckMasterAndRecruitment()
{
    const int egypt = 5;
    Check(Policy.EligibleMaster(true, true, egypt, egypt), "promoted Egyptian style in any biome");
    Check(!Policy.EligibleMaster(true, false, egypt, egypt), "unpromoted squire");
    Check(!Policy.EligibleMaster(false, true, egypt, egypt), "mod disabled");
    Check(!Policy.EligibleMaster(true, true, 4, egypt), "restyled knight");
    Check(Policy.ArcherCapacity(4, true) == 6 && Policy.ArcherCapacity(4, false) == 4, "4→6→4");
    Check(Policy.ArcherCapacity(5, false) == 5, "preserve nonstandard native baseline");
    Check(Policy.FreeSlot(false, true) == 0 && Policy.FreeSlot(true, false) == 1, "recruit lowest free slot");
    Check(Policy.FreeSlot(true, true) == -1 && Policy.EscortLimit == 2, "two-escort limit");
    Check(Policy.InitialCoins == 2 && Policy.CoinCapacity == 6, "initial coins and capacity");
    Check(Policy.ClampCoins(7) == 6 && Policy.ClampCoins(-1) == 0 && Policy.ClampCoins(4) == 4, "carry wallet limits");
    Check(Policy.IsSafeTerritory(true, 80f) && Policy.IsSafeTerritory(false, -12f), "wall or campfire safety");
    Check(!Policy.IsSafeTerritory(false, 12.001f), "unsafe beyond campfire boundary");
    Check(Math.Abs(Policy.ComputeEscortTargetX(10f, 1f, 0) - 9.55f) < 0.0001f, "leading slot on right-facing knight");
    Check(Math.Abs(Policy.ComputeEscortTargetX(10f, -1f, 1) - 10.85f) < 0.0001f, "trailing slot on left-facing knight");
    Check(Math.Abs(Policy.ComputeFollowSpeed(1.4f, 1.8f, 1.0f) - 1.8f) < 0.0001f, "match master goal speed nearby");
    Check(Math.Abs(Policy.ComputeFollowSpeed(1.4f, 1.6f, 2.5f) - 2.0f) < 0.0001f, "catch-up boost when far");
    Check(Policy.CanUseStowawayTarget(false, true) && !Policy.CanUseStowawayTarget(false, false), "boats enable stowaway boarding");
    Check(Policy.CanSeekCoin(true, false, false, false, 3f), "coin distance inclusive");
    Check(!Policy.CanSeekCoin(true, false, false, false, 3.01f)
        && !Policy.CanSeekCoin(true, true, false, false, 1f)
        && !Policy.CanSeekCoin(true, false, true, false, 1f)
        && !Policy.CanSeekCoin(true, false, false, true, 1f)
        && !Policy.CanSeekCoin(false, false, false, false, 1f), "coin restrictions");
}

void CheckWallEscortFormation()
{
    Check(Policy.WallDefenseZone == 4f, "wall defense zone");
    foreach (float side in new[] { -1f, 1f })
    {
        float wallX = side * 10f;
        float inwardFacing = -side;
        for (int slot = 0; slot < Policy.EscortLimit; slot++)
        {
            foreach (float depth in new[] { 0f, 1f, 4f })
            {
                float masterX = wallX - side * depth;
                float expected = Policy.ComputeEscortTargetX(masterX, side, slot);
                Check(Policy.ComputeEscortTargetX(masterX, inwardFacing, slot, true, side, wallX, false, false) == expected,
                    "inward-facing master keeps escort behind at wall defense depth");
                Check(Policy.ComputeEscortTargetX(masterX, side, slot, true, side, wallX, false, false) == expected,
                    "outward-facing master keeps ordinary placement");
            }

            float nearWall = wallX - side;
            float native = Policy.ComputeEscortTargetX(nearWall, inwardFacing, slot);
            Check(Policy.ComputeEscortTargetX(nearWall, inwardFacing, slot, false, side, wallX, false, false) == native,
                "absent or broken wall keeps native placement");
            Check(Policy.ComputeEscortTargetX(nearWall, inwardFacing, slot, true, side, wallX, true, false) == native,
                "charging keeps native placement");
            Check(Policy.ComputeEscortTargetX(nearWall, inwardFacing, slot, true, side, wallX, false, true) == native,
                "retreating keeps native placement");
            Check(Policy.ComputeEscortTargetX(nearWall, inwardFacing, slot, true, 0f, wallX, false, false) == native,
                "invalid side keeps native placement");
            foreach (float depth in new[] { -0.01f, 4.01f })
            {
                float masterX = wallX - side * depth;
                Check(Policy.ComputeEscortTargetX(masterX, inwardFacing, slot, true, side, wallX, false, false)
                    == Policy.ComputeEscortTargetX(masterX, inwardFacing, slot), "outside defense zone keeps native placement");
            }
            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            {
                Check(Policy.ComputeEscortTargetX(nearWall, inwardFacing, slot, true, side, invalid, false, false) == native,
                    "invalid wall keeps native placement");
                Check(Policy.ComputeEscortTargetX(invalid, inwardFacing, slot, true, side, wallX, false, false).Equals(invalid),
                    "invalid master follows native calculation");
            }
        }
    }
}

void CheckDamageAndIsolation()
{
    Check(Policy.CanForwardDamage(false, true, 1, false, false, true), "eligible hit");
    Check(!Policy.CanForwardDamage(true, true, 1, false, false, true), "damage forwarding cannot reenter");
    Check(!Policy.CanForwardDamage(false, true, 1, true, false, true), "master invulnerable");
    Check(!Policy.CanForwardDamage(false, true, 1, false, true, true), "master inspired invulnerability");
    Check(!Policy.CanForwardDamage(false, true, 1, false, false, false), "master source immunity");
    Check(!Policy.CanForwardDamage(false, true, 0, false, false, true), "zero damage");
    Check(!Policy.CanForwardDamage(false, false, 1, false, false, true), "ineligible master");
    Check(Policy.CanIntercept(true, false, false, false, false, true, 4.5f), "intercept at 4.5");
    Check(!Policy.CanIntercept(true, false, false, false, false, true, 4.5001f), "out of intercept range");
    Check(!Policy.CanIntercept(true, false, false, false, true, true, 0f), "escort invulnerable");
    Check(!Policy.CanIntercept(true, false, false, false, false, false, 0f), "escort source immunity");
    Check(!Policy.CanIntercept(true, true, false, false, false, true, 0f), "embarked escort");
    Check(!Policy.CanIntercept(true, false, true, false, false, true, 0f), "inert escort");
    Check(!Policy.CanIntercept(true, false, false, true, false, true, 0f), "dead escort");
    Check(!Policy.CanIntercept(false, false, false, false, false, true, 0f), "inactive escort");
    Check(!Policy.IsIsolated(false, false) && Policy.IsIsolated(true, false) && Policy.IsIsolated(false, true),
        "isolate tracked escorts and synchronous spawns");
}

void CheckWallOccludedDamageForwarding()
{
    const int bossId = 42;
    foreach (float side in new[] { -1f, 1f })
    {
        float bossX = side * 11f;
        float masterX = side * 10.3f;
        float insideX = side * 9.5f;
        float outsideX = side * 11.5f;
        float insideDistance = Math.Abs(masterX - insideX);
        float outsideDistance = Math.Abs(masterX - outsideX);

        bool Occluded(float targetX, bool activeScope = true, bool intactWall = true)
            => BossWallOcclusionPolicy.ShouldBlockImpact(activeScope, bossId, bossId, false, bossX, targetX,
                intactWall && side < 0f, -10f, intactWall && side > 0f, 10f);

        Check(!Occluded(masterX) && Policy.CanForwardDamage(false, true, 1, false, false, true),
            $"wall {side}: outside master receives bash");
        Check(insideDistance < outsideDistance
            && Policy.CanIntercept(true, false, false, false, false, true, insideDistance),
            $"wall {side}: inside escort would normally be the nearest eligible candidate");
        Check(Occluded(insideX)
            && !Policy.CanIntercept(true, false, false, false, false, true, insideDistance, Occluded(insideX)),
            $"wall {side}: protected escort cannot intercept, so master keeps damage if alone");
        Check(!Occluded(outsideX)
            && Policy.CanIntercept(true, false, false, false, false, true, outsideDistance, Occluded(outsideX)),
            $"wall {side}: outside escort can still intercept");
        Check(Policy.CanIntercept(true, false, false, false, false, true, insideDistance, Occluded(insideX, activeScope: false))
            && Policy.CanIntercept(true, false, false, false, false, true, insideDistance, Occluded(insideX, intactWall: false)),
            $"wall {side}: ordinary interception resumes without active bash or intact wall");
        Check(!Policy.CanIntercept(true, false, false, false, true, true, outsideDistance, Occluded(outsideX)),
            $"wall {side}: outside escort still respects existing eligibility");
    }
}

void CheckPersistenceAndBoarding()
{
    Check(Policy.ExcludedEmbarkeeScore == 100000 && Policy.StowawaySlot == -1, "native embark sentinel/slot");
    Check(Policy.AllowEmbarkTarget(false, false, 4)
        && Policy.AllowEmbarkTarget(true, true, -1)
        && !Policy.AllowEmbarkTarget(true, false, -1)
        && !Policy.AllowEmbarkTarget(true, true, 0), "only internal escort stowaway assignment");
    Check(Policy.MatchesCarryForward(new[] { 2, 2, 4 }, new[] { 2, 2, 4 }), "carry matching preserves repeated wallets by ordinal");
    Check(!Policy.MatchesCarryForward(new[] { 2, 2, 4 }, new[] { 2, 4, 2 })
        && !Policy.MatchesCarryForward(new[] { 2, 2, 4 }, new[] { 2, 2 }), "reject different native carry order/size");

    var carried = new Policy.CarriedMaster(1, Guid.NewGuid(), new[] { new Policy.CarriedEscort(1, 6, true) });
    var restored = JsonSerializer.Deserialize<Policy.CarriedMaster>(JsonSerializer.Serialize(carried));
    Check(restored.Ordinal == 1 && restored.Identity == carried.Identity && restored.Escorts[0] == carried.Escorts[0],
        "voyage retains master order, identity, escort slot, coins and gender");

    Policy.SavedEscort[] bindings = { new("escortA", "master", 0), new("escortB", "master", 1) };
    var index = new Dictionary<string, Policy.SavedEscort>();
    var persisted = JsonSerializer.Deserialize<Policy.SavedEscort[]>(JsonSerializer.Serialize(bindings));
    Check(Policy.TryIndexSave(persisted, index) && index["escortB"] == bindings[1], "same-island unique-ID mapping");
    Check(!Policy.TryIndexSave(new[] { bindings[0], new Policy.SavedEscort("escortC", "master", 0) }, index)
        && index.Count == 0, "duplicate slot rejected atomically");
    Check(!Policy.TryIndexSave(new[] { bindings[0], new Policy.SavedEscort("escortA", "other", 1) }, index),
        "duplicate escort ID rejected");
    Check(!Policy.TryIndexSave(new[] { new Policy.SavedEscort("escortA", "escortA", 0) }, index)
        && !Policy.TryIndexSave(new[] { bindings[0], new Policy.SavedEscort("master", "other", 1) }, index),
        "escort IDs cannot act as masters");
    Check(!Policy.TryIndexSave(new[] { new Policy.SavedEscort("escortA", "master", 2) }, index), "invalid slot rejected");
}

void CheckNetwork()
{
    var entries = Enumerable.Range(0, 41).Select(n => new Sync.Entry(
        (uint)(100 + n / 2), (uint)(200 + n), (byte)((n % 2) | Sync.Female | Sync.Blocking | Sync.Retreating))).ToArray();
    var parts = Sync.Encode(1, entries);
    Check(CoopRpcTransport.ChannelEgyptKnightSquires == 14 && parts.Length == 3
        && parts.All(p => p.Length <= CoopRpcTransport.MaxPayloadBytes), "bounded Channel 14 payload");
    var frame = new byte[CoopRpcTransport.MaxFrameBytes];
    int size = CoopRpcTransport.WriteFrame(frame, CoopRpcTransport.ChannelEgyptKnightSquires, Sync.SnapshotKind, parts[0]);
    Check(CoopRpcTransport.PeekFrame(frame.AsSpan(0, size), channel => channel == 14, out byte channel, out byte kind) == size
        && channel == 14 && kind == Sync.SnapshotKind, "shared transport framing");
    var codec = new Sync.Reassembler();
    Check(!codec.Receive(parts[2], out _) && !codec.Receive(parts[0], out _) && !codec.Receive(parts[0], out _), "out of order and duplicate fragments");
    Check(codec.Receive(parts[1], out var snapshot) && snapshot.SequenceEqual(entries), "atomic reassembly");
    Check(snapshot[1].Slot == 1 && snapshot[1].Has(Sync.Female) && snapshot[1].Has(Sync.Blocking)
        && snapshot[1].Has(Sync.Retreating), "all status flags");
    Check(!codec.Receive(parts[0], out _), "completed sequence replay");
    Check(!codec.Receive(parts[0].AsSpan(1), out _), "invalid schema");
    Check(!codec.Receive(parts[1].AsSpan(0, parts[1].Length - 1), out _), "truncated payload");
    var newParts = Sync.Encode(2, entries);
    Check(!codec.Receive(newParts[0], out _), "partial newer snapshot");
    Check(codec.Receive(Sync.Encode(3, Array.Empty<Sync.Entry>())[0], out snapshot) && snapshot.Length == 0,
        "empty snapshot unbinds and supersedes incomplete sequence");
    Check(!codec.Receive(newParts[1], out _), "superseded fragments cannot revive bindings");
    var invalid = Sync.Encode(4, new[] { entries[0], entries[0] })[0];
    Check(!codec.Receive(invalid, out _), "duplicate escort and master slot rejected");
    invalid = Sync.Encode(5, new[] { entries[0] })[0];
    invalid[^1] = 0x80;
    Check(!codec.Receive(invalid, out _), "unknown status flags rejected");
    invalid = Sync.Encode(6, new[] { entries[0] })[0];
    BinaryPrimitives.WriteUInt32LittleEndian(invalid.AsSpan(12), entries[0].MasterNetId);
    Check(!codec.Receive(invalid, out _), "binding to the same net ID rejected");
    Check(codec.Receive(Sync.Encode(7, new[] { new Sync.Entry(0, 1, 0) })[0], out _), "first dynamic ID may be zero");
    codec.Reset();
    Check(codec.Receive(Sync.Encode(uint.MaxValue, Array.Empty<Sync.Entry>())[0], out _)
        && codec.Receive(Sync.Encode(1, Array.Empty<Sync.Entry>())[0], out _), "generation reset and serial wraparound");
}

void CheckProductionSource()
{
    var root = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (root != null && !Directory.Exists(Path.Combine(root.FullName, "il2cpp"))) root = root.Parent;
    if (root == null) throw new InvalidOperationException("Cannot locate repository");
    string Source(string name) => File.ReadAllText(Path.Combine(root.FullName, "il2cpp", name + ".cs"));

    string runtime = Source("PatchRoles_EgyptKnightSquires");
    string network = Source("EgyptKnightSquiresNetwork");
    foreach (var name in new[] { "Peasant.OnEnable", "Peasant.OnDisable", "Kingdom.AddKnight", "Kingdom.RemoveKnight",
                 "Stats.SetStat", "Knight.GetNumArchersNeeded", "Knight.CanJoinFormation", "Knight.CanPickupDroppable",
                 "Knight.ShouldGrabArmor", "Knight.ShouldGrabArmorCloseToBase", "Knight.OnTriggerEnter2D",
                 "Knight.ShouldGoToWall", "Knight.ShouldAssemble", "Knight.ShouldCharge", "Knight.ShouldGotoFormation",
                 "Knight.ShouldGoToPillar", "Knight.ShouldGrabCoin", "Damageable.ReceiveDamage",
                 "EmbarkableRegistrar.CalculateEmbarkeeScore", "Embarkee.SetEmbarkableTarget",
                 "EmbarkableRegistrar.GetKnightCoinCount", "CampaignSaveData.PopulateCarryForward",
                 "CampaignSaveData.SpawnCarryForwardUnits", "IslandSaveData.Save", "IslandSaveData.TryPopObjectsToScene",
                 "IslandSaveData.TryCreateOrFind", "Managers.PrepareUnload" })
        Check(runtime.Contains("nameof(" + name + ")"), "native hook " + name);

    foreach (var forbidden in new[] { "FindObjectsOfType", "Resources.LoadAll(\"\")", "0.775f", "typeof(Knight), \"Update\"",
                 "IncrementFriendlyStat", "DecrementFriendlyStat", "foreach (var archer in knight._archers" })
    {
        Check(!runtime.Replace("FindObjectsOfTypeAll", "").Contains(forbidden)
            && !network.Contains(forbidden), "forbidden API " + forbidden);
    }
    Check(!Regex.IsMatch(runtime, @"foreach[^\r\n]*\b_embarkees\b"), "avoid native HashSet enumeration");
    Check(runtime.Contains("Priority.High") && runtime.Contains("finally { _forwardingDamage = false; }")
        && runtime.Contains("recipient.ReceiveDamage(damage, damager, source, force)"), "priority and exception-safe forwarding");
    Check(runtime.Contains("=> __runOriginal && ForwardDamage(__instance, __0, __1, __2, __3)"),
        "HarmonyX damage veto prevents squire forwarding");
    Check(Regex.IsMatch(runtime, @"!Policy\.CanIntercept\([^;]+distance,\s*PatchWorld_BossWallOcclusion\.ShouldBlockActiveBash\(damageable, damager, source\)\)\) continue;")
        && runtime.Contains("if (recipient == null) return true;"), "ForwardDamage excludes occluded candidates and preserves unredirected damage");
    Check(Source("PatchWorld_BossWallOcclusion").Contains("if (!ShouldBlockActiveBash(__instance, __1, __2)) return true;"),
        "damage guard uses the shared bash occlusion decision");
    Check(runtime.Contains("wallSide = kingdom.GetGuardPosition(master.side).Key;")
        && runtime.Contains("TryGetIntactWallX(kingdom, wallSide, out intactWallX)")
        && runtime.Contains("(float)wallSide, intactWallX, master.isCharging, master.isRetreating"),
        "escort formation uses the resolved guard side for wall position and target");
    Check(runtime.Contains("_scopedKnightStat") && runtime.Contains("HarmonyFinalizer")
        && runtime.Contains("Promote(\"Squire\")"), "promotion and native lifecycle isolation");
    Check(runtime.Contains("SpawnNearP1<Knight>") && runtime.Contains("BindLoadedReceipt")
        && runtime.Contains("Policy.MatchesCarryForward"), "native carry binding");
    Check(network.Contains("ChannelEgyptKnightSquires") && network.Contains("GetObjectFromID")
        && network.Contains("#elif ANDROID"), "transport bridge and Android fallback");
    Check(runtime.Contains("IsInspired()") && runtime.Contains("PendingDemotes"), "inspired guard and safe disembark demote");
    Check(!Source("EntityUpdateDispatch").Contains("PatchRoles_EgyptKnightSquires")
        && !Source("WorldConfigProfiles").Contains("EgyptKnightSquiresNetwork"), "shared dispatches compile independently");
}

CheckMasterAndRecruitment();
CheckWallEscortFormation();
CheckDamageAndIsolation();
CheckWallOccludedDamageForwarding();
CheckPersistenceAndBoarding();
CheckNetwork();
CheckProductionSource();
Console.WriteLine($"Egypt knight legion: {checks} checks passed.");
