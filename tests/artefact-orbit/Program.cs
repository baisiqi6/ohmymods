using System;
using System.Linq;
using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.ArtefactOrbitPolicy;

int checks = 0;
int failures = 0;
void Check(bool condition, string name)
{
    checks++;
    if (condition) Console.WriteLine("PASS " + name);
    else
    {
        failures++;
        Console.Error.WriteLine("FAIL " + name);
    }
}

bool Order(ArtefactOrbitPlayerState player, params int[] ids)
    => player.Orbit.Select(entry => entry.ItemType).SequenceEqual(ids);

const float ppu = ArtefactOrbitArtContract.PixelsPerUnit;
foreach (var (width, height, expected, name) in new[]
{
    (15f, 15f, 1.28f, "15px book and shield"),
    (31f, 20f, 0.78f * ppu / 31f, "31px hammer"),
    (22f, 37f, 0.78f * ppu / 37f, "37px bow"),
    (18f, 46f, 0.58f, "46px Loki staff"),
    (132f, 146f, 0.58f, "132x146 oversized bounds"),
    (230f, 172f, 0.58f, "230x172 oversized bounds")
})
    Check(MathF.Abs(Policy.ComputeIconScale(width / ppu, height / ppu) - expected) < 0.00001f, "icon scale " + name);
Check(Policy.ComputeIconScale(0f, 0f) == 1f && Policy.ComputeIconScale(0.001f, 0f) == 1f
    && Policy.ComputeIconScale(float.NaN, 1f) == 1f && Policy.ComputeIconScale(1f, float.NaN) == 1f
    && Policy.ComputeIconScale(1f, float.PositiveInfinity) == 1f, "icon scale handles invalid dimensions");

var ice = (0.42f, 0.84f, 1.00f);
var gold = (1.00f, 0.84f, 0.38f);
var sun = (1.00f, 0.80f, 0.26f);
var teal = (0.34f, 0.92f, 0.82f);
var accents = new[] { ice, (0.46f, 0.96f, 0.88f), ice, ice, (1.00f, 0.56f, 0.22f), gold, gold, gold, sun, teal, teal, sun };
bool IsColorChannel(float value) => value is >= 0f and <= 1f;
for (int i = 0; i < accents.Length; i++)
{
    var (red, green, blue) = Policy.ResolveRealmAccent(i + 1);
    Check((red, green, blue) == accents[i] && IsColorChannel(red) && IsColorChannel(green) && IsColorChannel(blue),
        "realm accent for artefact " + (i + 1));
}

var state = new ArtefactOrbitPlayerState();
Check(Policy.MaxExtensionSlots == 5 && Policy.MaxExtensionSlots + 1 == 6
    && Enumerable.Range(0, 7).Select(Policy.UnlockPrice).SequenceEqual(new[] { 12, 24, 36, 48, 60, 0, 0 })
    && Policy.SwitchSlotPrice == 1
    && ArtefactOrbitArtContract.NorseSkin.OrbAnchors.Length == 5
    && ArtefactOrbitArtContract.GreeceSkin.OrbAnchors.Length == 5
    && ArtefactOrbitArtContract.EgyptSkin.OrbAnchors.Length == 5
    && ArtefactOrbitArtContract.ForBiome(CrossWorldArtefactsPolicy.NorseBiomeIndex).UnlockLocalX == -0.59375f
    && ArtefactOrbitArtContract.ForBiome(CrossWorldArtefactsPolicy.GreeceBiomeIndex).SwitchLocalX == 1.25000f
    && ArtefactOrbitArtContract.ForBiome(CrossWorldArtefactsPolicy.EgyptBiomeIndex).SwitchLocalX == 1.65625f
    && Policy.OrbitShrineHalfWidth >= 2.75f && Policy.OrbitShrineHalfWidth <= 3.0f,
    "five-slot cap, 3-biome skin contract and price ladder");
Check(!state.CycleEnabledSlots(out int dropped) && dropped == 0, "toggle hidden before first unlock");
Check(!state.TryRotate(1, 2f, out _, out _, out _), "rotation requires a populated enabled orbit");
for (int i = 1; i <= Policy.MaxExtensionSlots; i++)
    Check(state.UnlockNextSlot() && state.UnlockedSlots == i && state.EnabledSlots == i, "unlock enables new cap " + i);
Check(!state.UnlockNextSlot() && state.UnlockedSlots == 5, "max unlock remains five");
state.Orbit.Add(new ArtefactOrbitEntry(2, 7f));
state.Orbit.Add(new ArtefactOrbitEntry(5, 3f));
state.Orbit.Add(new ArtefactOrbitEntry(7, 0f));
state.Orbit.Add(new ArtefactOrbitEntry(9, 4f));
state.Orbit.Add(new ArtefactOrbitEntry(11, 2f));

Check(state.TryRotate(1, 4f, out int hand, out float cd, out int tail) && hand == 2 && cd == 7f && tail == 4
    && Order(state, 5, 7, 9, 11, 1) && state.Orbit[4].RemainingCooldown == 4f, "five-slot rotation preserves order and both cooldowns");
Check(state.TryRotate(0, 9f, out hand, out cd, out tail) && hand == 5 && cd == 3f && tail == -1
    && Order(state, 7, 9, 11, 1), "empty hand rotation shortens queue cleanly");

state.ApplyShrinePurchase(0, 0f, 8, out var result);
Check(result.NewHandItem == 8 && result.NewHandCd == 0f && Order(state, 7, 9, 11, 1), "buy with empty hand");
state.ApplyShrinePurchase(8, 9f, 6, out result);
Check(result.NewHandItem == 6 && result.NewHandCd == 0f && result.OutgoingIndex == 4
    && Order(state, 7, 9, 11, 1, 8) && state.Orbit[4].RemainingCooldown == 9f, "buy with fifth slot sends old hand to tail");
state.ApplyShrinePurchase(6, 5f, 3, out result);
Check(result.NewHandItem == 3 && result.NewHandCd == 0f && Order(state, 7, 9, 11, 1, 8), "buy with full five-slot orbit replaces hand");
state.ApplyShrinePurchase(3, 2f, 1, out result);
Check(result.NewHandItem == 1 && result.NewHandCd == 4f && result.FromOrbit && result.OutgoingIndex == 3
    && Order(state, 7, 9, 11, 3, 8) && state.Orbit[3].RemainingCooldown == 2f, "buy in-orbit item swaps in place");
state.ApplyShrinePurchase(1, 8f, 1, out result);
Check(result.NewHandCd == 8f && Order(state, 7, 9, 11, 3, 8), "same-item purchase is idempotent");
state.ApplyShrinePurchase(1, 8f, 0, out result);
Check(result.NewHandItem == 0 && result.NewHandCd == 0f && Order(state, 7, 9, 11, 3, 8), "buy None clears hand");
state.ApplyShrinePurchase(0, 0f, 8, out result);
Check(result.NewHandItem == 8 && result.NewHandCd == 9f && Order(state, 7, 9, 11, 3), "buy in-orbit from empty hand removes entry");

Check(state.TickCooldowns(0f) == 0 && state.TickCooldowns(float.NaN) == 0
    && state.TickCooldowns(float.PositiveInfinity) == 0 && state.TickCooldowns(-1f) == 0
    && state.Orbit[3].RemainingCooldown == 2f, "paused and invalid dt freeze cooldown");
Check(state.TickCooldowns(0.75f) == 0 && state.Orbit[3].RemainingCooldown == 1.25f, "decrements scaled game time");
Check(state.TickCooldowns(2f) == ((1 << 2) | (1 << 3)) && state.Orbit[2].RemainingCooldown == 0f
    && state.Orbit[3].RemainingCooldown == 0f && state.Orbit[3].FlashRemaining == Policy.ReadyFlashDuration,
    "cooldown crossing signals and flashes once");
Check(state.TickCooldowns(0.1f) == 0 && state.Orbit[3].FlashRemaining < Policy.ReadyFlashDuration
    && state.TickCooldowns(0.3f) == 0 && state.Orbit[3].FlashRemaining == 0f, "flash expires without repeat chime");

Check(state.CycleEnabledSlots(out dropped) && state.EnabledSlots == 0 && dropped == 4 && Order(state),
    "shrinking from five to zero drops all trailing entries");
for (int i = 1; i <= 5; i++)
    Check(state.CycleEnabledSlots(out dropped) && state.EnabledSlots == i && dropped == 0, "cycle enable " + i);
Check(new ArtefactOrbitPlayerState(1, 0).UnlockNextSlot(), "unlock while slots are disabled");
var disabled = new ArtefactOrbitPlayerState(5, 0);
disabled.ApplyShrinePurchase(3, 9f, 2, out result);
Check(result.NewHandItem == 2 && result.NewHandCd == 0f && Order(disabled), "disabled five slots preserve native purchase");

const int norse = CrossWorldArtefactsPolicy.NorseBiomeIndex;
const int egypt = CrossWorldArtefactsPolicy.EgyptBiomeIndex;
Check(Policy.RequiredForeignShrines(false) == 1 && Policy.RequiredForeignShrines(true) == 2,
    "available realm threshold");
Check(Policy.CanShowMonument(true, true, false, norse, false, true, true)
    && Policy.CanShowMonument(true, true, false, egypt, true, true, true)
    && !Policy.CanShowMonument(true, true, false, egypt, false, true, true), "shrine gate follows available realms");
Check(!Policy.CanShowMonument(false, true, false, norse, true, true, true)
    && !Policy.CanShowMonument(true, false, false, norse, true, true, true)
    && !Policy.CanShowMonument(true, true, true, norse, true, true, true)
    && !Policy.CanShowMonument(true, true, false, norse, true, false, true), "feature, authority, challenge and native shrine gate");
state.Orbit.Add(new ArtefactOrbitEntry(7, 13f));
Check(!Policy.CanShowMonument(true, true, false, norse, true, true, false)
    && Policy.CanShowMonument(true, true, false, norse, true, true, true)
    && state.UnlockedSlots == 5 && Order(state, 7), "wall shrink and gate restoration preserve five slots and queue");
var left = Policy.ComputeOrbitOffset(0, 3, 0f, 1f);
var right = Policy.ComputeOrbitOffset(0, 3, 0f, -1f);
var tailOffset = Policy.ComputeOrbitOffset(2, 3, 0f, 1f);
Check(left.X < 0f && right.X == -left.X && tailOffset.X < left.X && tailOffset.Y > left.Y && tailOffset.Z != left.Z,
    "three-slot single arc follows facing with staggered height and depth");
var five = Enumerable.Range(0, 5).Select(i => Policy.ComputeOrbitOffset(i, 5, 0f, 1f)).ToArray();
bool fiveCompact = five.All(p => p.X <= -0.8f && p.X >= -2.1f);
bool fiveSeparated = true;
for (int p = 0; p < five.Length; p++)
    for (int q = p + 1; q < five.Length; q++)
    {
        float dx = five[p].X - five[q].X, dy = five[p].Y - five[q].Y;
        if (dx * dx + dy * dy < 0.30f) fiveSeparated = false;
    }
Check(fiveCompact && fiveSeparated, "five-slot double-layer crown stays compact without overlap");

var doc = new ArtefactOrbitSaveDocument(false, null);
var a = doc.BindInitialCampaign(0, 0);
var b = doc.BindInitialCampaign(1, egypt);
for (int k = 0; k < 5; k++) a.Players[0].UnlockNextSlot();
a.Players[0].Orbit.Add(new ArtefactOrbitEntry(2, 3.5f, 0.2f));
a.Players[0].Orbit.Add(new ArtefactOrbitEntry(4, 1.5f));
a.Players[0].Orbit.Add(new ArtefactOrbitEntry(6, 0f));
a.Players[0].Orbit.Add(new ArtefactOrbitEntry(8, 2.25f));
a.Players[0].Orbit.Add(new ArtefactOrbitEntry(10, 5.5f));
a.Players[0].HandItem = 7;
a.Players[0].HandRemainingCd = 6.25f;
a.Players[1].UnlockNextSlot();
a.Players[1].CycleEnabledSlots(out _);
b.Players[1].UnlockNextSlot();
b.Players[1].UnlockNextSlot();
Check(!doc.TrySerializeStaged(new[] { a, b }, out _), "no write without a native capture");
a.Stage(norse);
b.Stage(egypt);
a.Players[0].Orbit[0].RemainingCooldown = 1f;
Check(doc.TrySerializeStaged(new[] { b, a }, out string json), "serialize captured records in current catalog order");
var reload = new ArtefactOrbitSaveDocument(true, json);
var loadedA = reload.BindInitialCampaign(1, norse);
var loadedB = reload.BindInitialCampaign(0, egypt);
Check(!reload.IsCorrupt && loadedA.Players[0].UnlockedSlots == 5 && loadedA.Players[0].EnabledSlots == 5
    && loadedA.Players[0].HandItem == 7 && loadedA.Players[0].HandRemainingCd == 6.25f
    && loadedA.Players[0].Orbit.Count == 5 && loadedA.Players[0].Orbit[0].RemainingCooldown == 3.5f
    && loadedA.Players[0].Orbit[4].RemainingCooldown == 5.5f && loadedA.Players[0].Orbit[0].FlashRemaining == 0f,
    "JSON roundtrip uses biome selected after campaign creation and snapshots hand and five-slot orbit");
Check(loadedA.Players[1].EnabledSlots == 0 && loadedA.Players[1].UnlockedSlots == 1
    && loadedB.Players[0].UnlockedSlots == 0 && loadedB.Players[1].EnabledSlots == 2, "campaign and player isolation");
Check(reload.TrySerializeStaged(new[] { loadedA }, out json), "serialize surviving campaign after deletion");
var deleted = new ArtefactOrbitSaveDocument(true, json);
Check(deleted.BindInitialCampaign(0, norse).Players[0].HandItem == 7
    && deleted.BindInitialCampaign(1, egypt).Players[1].UnlockedSlots == 0, "catalog compacts without inheriting deleted state");
var challengeDoc = new ArtefactOrbitSaveDocument(true, json);
var challengeA = challengeDoc.BindInitialCampaign(0, norse);
var challengeB = challengeDoc.BindInitialCampaign(1, egypt);
Check(challengeDoc.TrySerializeStaged(new[] { challengeB }, out string afterChallengeDelete)
    && new ArtefactOrbitSaveDocument(true, afterChallengeDelete).BindInitialCampaign(0, egypt).Players[1].UnlockedSlots == 0
    && new ArtefactOrbitSaveDocument(true, afterChallengeDelete).BindInitialCampaign(0, norse).Players[0].HandItem == 0,
    "compacting surviving campaign after deleting first slot clears deleted state");
Check(deleted.TrySerializeStaged(Array.Empty<ArtefactOrbitCampaign>(), out json)
    && new ArtefactOrbitSaveDocument(true, json).BindInitialCampaign(0, norse).Players[0].HandItem == 0,
    "deleting every campaign clears the document");
var malformed = new ArtefactOrbitSaveDocument(true, "{");
Check(malformed.IsCorrupt && !malformed.TrySerializeStaged(new[] { a }, out _), "malformed saves are preserved");

Console.WriteLine($"ArtefactOrbitTests: {checks - failures}/{checks} passed");
return failures == 0 ? 0 : 1;
