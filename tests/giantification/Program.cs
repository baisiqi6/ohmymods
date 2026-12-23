using KingdomEnhancedMod;
using UnityEngine;

int checks = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checks++;
}

foreach (var (input, expected) in new[]
{
    (float.NaN, 1.75f), (float.PositiveInfinity, 1.75f), (0f, 1.25f),
    (3.1f, 3f), (1.77f, 1.75f), (1.78f, 1.80f)
})
    Check(GiantificationPolicy.SanitizeScale(input) == expected, $"scale {input}");
foreach (float y in new[] { 0.5f, 1f, 1.75f, 3f, -1.75f, 0f, float.NaN })
{
    var scale = GiantificationPolicy.ComputeProxyScale(1.75f, y);
    float parentY = float.IsFinite(y) && y != 0f ? y : 1f;
    Check(scale.X == 1.75f && Math.Abs(parentY * scale.Y - 1.75f) < 0.00001f, $"proxy parent Y {y}");
}

foreach (var (kind, promotion) in new[] { (GiantKind.Berserker, 6), (GiantKind.Knight, 8), (GiantKind.Javelin, 6) })
{
    byte bit = GiantificationPolicy.SlotBit(kind);
    Check(GiantificationPolicy.Price(kind, 0, 0) == 12, $"unlock {kind}");
    Check(GiantificationPolicy.Price(kind, bit, 0) == 0, $"block {kind}");
    Check(GiantificationPolicy.Price(kind, bit, bit) == promotion, $"promote {kind}");
}
Check(GiantificationPolicy.Price(GiantKind.Projectile, 0, 7) == 0, "no projectile slot");
Check(GiantificationPolicy.CoinsPaid(19, 7, 12), "host accepts a fully debited payment");
Check(!GiantificationPolicy.CoinsPaid(19, 8, 12) && !GiantificationPolicy.CoinsPaid(10, 0, 12)
    && !GiantificationPolicy.CoinsPaid(19, 19, 12), "host refuses partial, insufficient and unchanged wallets");
Check(ColossusShrineArtContract.ForBiome(5) == "Greece"
    && ColossusShrineArtContract.ForBiome(0) == "Nordic" && ColossusShrineArtContract.ForBiome(3) == "Nordic"
    && ColossusShrineArtContract.ForBiome(6) == "Ancient" && ColossusShrineArtContract.ForBiome(2) == "Ancient"
    && ColossusShrineArtContract.ForBiome(1) == "Ancient" && ColossusShrineArtContract.ForBiome(-1) == "Ancient", "biome routing");
for (int i = 0; i < 3; i++)
    Check(ColossusShrineArtContract.SlotX(i) == new[] { -2f, 0f, 2f }[i], $"slot {i}");

var tracker = new GiantJavelinArrowTracker();
for (int i = 1; i <= 3; i++)
{
    Check(tracker.Hit(i) == GiantJavelinArrowTracker.Impact.Pierce, $"enemy {i} penetrated");
    Check(tracker.Hit(i) == GiantJavelinArrowTracker.Impact.Duplicate, $"enemy {i} deduplicated");
}
Check(tracker.RemainingExtraPierces == 0 && tracker.Hit(4) == GiantJavelinArrowTracker.Impact.Native, "fourth impact uses native drop");
Check(Math.Abs(GiantificationPolicy.ResistHorizontalImpulse(-4f, -14f) + 7.2f) < 0.0001f, "reduce impulse while preserving self-motion");
Check(GiantificationPolicy.ResistHorizontalImpulse(7f, 7f) == 7f, "unchanged jump velocity");
Check(GiantificationPolicy.KnightCapacity(4, 0) == 9 && GiantificationPolicy.KnightCapacity(4, 12) == 12, "wallet preserves higher buff");
Check(GiantificationPolicy.KnightWallet(4, 4, 4, 6, active: true) == (9, 9), "giant wallet raises capacity and tax threshold");
Check(GiantificationPolicy.KnightWallet(4, 12, 14, 13, active: true) == (13, 14), "giant wallet retains coins and higher native taxes");
Check(GiantificationPolicy.KnightWallet(4, 4, 3, 9, active: false) == (9, 3)
    && GiantificationPolicy.KnightWallet(4, 4, 3, 8, active: false) == (8, 3)
    && GiantificationPolicy.KnightWallet(4, 4, 3, 3, active: false) == (4, 3), "retired live wallet follows natural spending");
Check(GiantificationPolicy.KnightWallet(4, 4, 3, 9, active: false, onRecycle: true) == (4, 3), "pooled wallet fully resets");
Check(GiantificationPolicy.JavelinSpeedScale * GiantificationPolicy.JavelinSpeedScale >= 1.5f, "shot speed supports the fixed range buff");
Check(GiantificationPolicy.ReduceDamage(1) == 1 && GiantificationPolicy.ReduceDamage(5) == 3, "fixed damage reduction");

var voyage = new GiantificationSaveDocument.Voyage { Land = 1, Group = 2, KnightCoins = new[] { 2, 4, 2 },
    KnightOrdinals = new[] { 2 }, Javelins = 3, TotalJavelins = 5 };
var slot = new GiantificationSaveDocument.Campaign
{
    UnlockedMask = 5,
    Carry = voyage,
    Islands = new() { [1] = new() { ["native-id"] = GiantKind.Berserker }, [2] = new() { ["native-id"] = GiantKind.Javelin } }
};
string json = GiantificationSaveDocument.Write(new() { slot, null, new() { UnlockedMask = 2 } });
Check(GiantificationSaveDocument.TryRead(json, out var loaded) && loaded.Count == 3 && loaded[1] == null, "campaign slot round trip");
Check(loaded[0].UnlockedMask == 5 && loaded[2].UnlockedMask == 2, "campaign unlock isolation");
Check(loaded[0].Islands[1]["native-id"] == GiantKind.Berserker && loaded[0].Islands[2]["native-id"] == GiantKind.Javelin, "island ID isolation");
Check(loaded[0].Carry.Matches(2, 2, new[] { 2, 4, 2 }, 5) && loaded[0].Carry.KnightOrdinals[0] == 2, "voyage preserves ordinal even with equal coins");
Check(!loaded[0].Carry.Matches(1, 2, new[] { 2, 4, 2 }, 5), "no voyage applied on source island");
Check(!loaded[0].Carry.Matches(2, 2, new[] { 4, 2, 2 }, 5), "reject changed coin ordering");
Check(!loaded[0].Carry.Matches(2, 2, new[] { 2, 4, 2 }, 4), "reject changed javelin roster");
Check(!GiantificationSaveDocument.TryRead("[broken", out _), "malformed prefs rejected");
Check(voyage.IdentityAt(0) == Guid.Empty && voyage.Matches(2, 2, new[] { 2, 4, 2 }, 5), "legacy voyage without receipts");
Guid knightIdentity = Guid.Parse("70a812ff-61d9-4d96-9824-ff42d3f49331");
voyage.KnightIdentities = new[] { knightIdentity.ToString("N") };
Check(GiantificationSaveDocument.TryRead(GiantificationSaveDocument.Write(new() { slot }), out var withReceipt)
    && withReceipt[0].Carry.IdentityAt(0) == knightIdentity, "voyage receipt round trip attached to matching ordinal");
foreach (var invalid in new[] { new[] { "", "" }, new[] { "not-a-guid" }, new[] { Guid.Empty.ToString("N") } })
{
    voyage.KnightIdentities = invalid;
    Check(!voyage.Matches(2, 2, new[] { 2, 4, 2 }, 5)
        && !GiantificationSaveDocument.TryRead(GiantificationSaveDocument.Write(new() { slot }), out _), "invalid voyage receipt rejected");
}
voyage.KnightIdentities = new[] { "" };
Check(voyage.ValidRoster() && voyage.IdentityAt(0) == Guid.Empty, "missing legacy receipt in matching slot");
var legacyPair = new GiantificationSaveDocument.Voyage
{
    Land = 2,
    Group = 2,
    KnightCoins = new[] { 4, 2, 4 },
    KnightOrdinals = new[] { 0, 2 },
    KnightIdentities = null,
    Javelins = 0,
    TotalJavelins = 0,
};
Guid firstLegacy = legacyPair.ResolveIdentityAt(0);
Guid secondLegacy = legacyPair.ResolveIdentityAt(1);
Check(firstLegacy != Guid.Empty && secondLegacy != Guid.Empty && firstLegacy != secondLegacy,
    "legacy pair generates distinct non-empty knight identities");
legacyPair.KnightIdentities = new[] { "", knightIdentity.ToString("N") };
Guid fallbackFirst = legacyPair.ResolveIdentityAt(0);
Check(fallbackFirst != Guid.Empty && fallbackFirst != knightIdentity
    && legacyPair.ResolveIdentityAt(1) == knightIdentity,
    "missing receipt slot generates new identity while preserving recorded receipt");

var receipts = new GiantificationPaymentReceipts();
receipts.Record(41, true);
receipts.Record(42, false);
receipts.Record(41, false);
Check(receipts.TryGet(41, out bool previous) && previous && !receipts.IsNew(41), "retry after another request replays original approval");
Check(receipts.TryGet(42, out bool denied) && !denied, "retries replay rejections too");
for (uint i = 43; i <= 58; i++) receipts.Record(i, true);
Check(!receipts.TryGet(41, out _) && !receipts.IsNew(41), "evicted receipt cannot charge twice");
receipts.Clear();
Check(receipts.IsNew(41) && !receipts.TryGet(42, out _), "new host binding clears previous receipts");
Check(GiantificationPaymentReceipts.ConfirmsUnlock(41, true, 2, 41, 3)
    && !GiantificationPaymentReceipts.ConfirmsUnlock(41, true, 2, 42, 3)
    && !GiantificationPaymentReceipts.ConfirmsUnlock(41, true, 2, 0, 3)
    && !GiantificationPaymentReceipts.ConfirmsUnlock(41, true, 2, 41, 1)
    && !GiantificationPaymentReceipts.ConfirmsUnlock(41, false, 2, 41, 3),
    "only the same request and newly unlocked slot can settle lost approval by snapshot");

var sync = new GiantificationSnapshot.Receiver();
var header = new GiantificationSnapshot.State(3, true, 2f, 7, 5, true, 5, 31f, 1f, 0f, 8, UnlockRequest: 41);
var roster = Enumerable.Range(1, 210).Select(id => new GiantificationSnapshot.Entry((short)id, (GiantKind)(id % 4))).ToArray();
var pages = GiantificationSnapshot.Encode(5, header, roster);
Check(pages.Length > 1 && pages.All(page => page.Length + 9 <= 192), "bounded frames including transport");
Check(!sync.Receive(pages[1], out _), "partial snapshot withheld");
Check(!sync.Receive(pages[1], out _), "duplicate page ignored");
var corrupted = (byte[])pages[0].Clone();
corrupted[^1] = 42;
Check(!sync.Receive(corrupted, out _), "invalid unit kind rejected");
GiantificationSnapshot.Snapshot snapshot = null;
for (int i = pages.Length - 1; i >= 0; i--)
    if (i != 1) sync.Receive(pages[i], out snapshot);
Check(snapshot is not null && snapshot.State == header && snapshot.Entries.SequenceEqual(roster), "out-of-order pages reassemble atomically");
Check(!sync.Receive(pages[0], out _), "stale repeat ignored");
var disabled = GiantificationSnapshot.Encode(6, header with { Enabled = false, Shrine = false }, Array.Empty<GiantificationSnapshot.Entry>());
Check(sync.Receive(disabled[0], out snapshot) && !snapshot.State.Shrine && !snapshot.State.Enabled && snapshot.Entries.Length == 0,
    "full removal snapshot");

var root = new GameObject("unit");
root.transform.localScale = new Vector3(-1f, 1.4f, 1f);
var source = root.AddComponent<SpriteRenderer>();
source.sprite = new object();
source.sharedMaterial = new object();
source.block = 23;
source.sortingOrder = 18;
source.flipX = true;
Check(GiantificationVisuals.Attach(root, source) && GiantificationVisuals.Attach(root, source), "proxy attach idempotent");
var visual = root.transform.children.Single();
var output = visual.gameObject.GetComponent<SpriteRenderer>();
Check(visual.gameObject.name == "KEM_GiantVisual" && visual.localPosition == Vector3.zero
    && visual.localRotation == Quaternion.identity && source.enabled && source.forceRenderingOff && output.block == 23
    && output.sprite == source.sprite && output.sharedMaterial == source.sharedMaterial
    && output.sortingOrder == 18 && output.flipX, "proxy copies native renderer state");
source.enabled = false;
source.block = 35;
GiantificationRuntime.ActiveScale = 3f;
GiantificationVisuals.SyncLate();
Check(!output.enabled && !source.enabled && output.block == 35 && root.transform.localScale.x == -1f
    && Math.Abs(visual.localScale.y * root.transform.localScale.y - 3f) < 0.00001f
    && visual.localScale.x == 3f, "visual follows hidden renderer and live scale without root mutation");
GiantificationVisuals.Detach(root.GetInstanceID());
Check(!source.enabled && !source.forceRenderingOff && !visual.gameObject.activeInHierarchy, "detaching restores native rendering state");
source.enabled = true;
source.FailRead = true;
Check(!GiantificationVisuals.Attach(root, source) && root.transform.children.Count == 0
    && source.enabled && !source.forceRenderingOff, "failed proxy attach rolls back source and child");
source.FailRead = false;
Check(GiantificationVisuals.Attach(root, source), "reused unit can grow again");
GiantificationVisuals.Clear();
Check(source.enabled && !source.forceRenderingOff && root.transform.children.Count == 0, "clear destroys proxy without touching source visibility");
Console.WriteLine($"Giantification: {checks} checks passed");

namespace KingdomEnhancedMod
{
    internal static class GiantificationPersistence
    {
        internal static void Warn(Exception error) { }
    }

    internal static class GiantificationRuntime
    {
        internal static bool ActiveEnabled => true;
        internal static float ActiveScale = 1.75f;
    }
}

namespace UnityEngine
{
    internal readonly record struct Vector3(float x, float y, float z)
    {
        internal static Vector3 zero => default;
    }
    internal readonly record struct Quaternion(float w)
    {
        internal static Quaternion identity => new(1f);
    }
    internal sealed class MaterialPropertyBlock { internal int Value; }
    internal class Object
    {
        internal static void Destroy(GameObject target) => target.transform.SetParent(null, false);
    }

    internal sealed class Transform(GameObject owner)
    {
        internal readonly GameObject gameObject = owner;
        internal Vector3 localScale, localPosition;
        internal Quaternion localRotation;
        internal readonly List<Transform> children = new();
        private Transform parent;

        internal void SetParent(Transform next, bool worldPositionStays)
        {
            parent?.children.Remove(this);
            parent = next;
            next?.children.Add(this);
        }
    }

    internal sealed class GameObject : Object
    {
        private static int nextId;
        private readonly int id = ++nextId;
        private readonly Dictionary<Type, SpriteRenderer> components = new();
        internal readonly Transform transform;
        internal readonly string name;
        internal bool activeInHierarchy = true;
        internal int layer;

        internal GameObject(string name)
        {
            this.name = name;
            transform = new Transform(this);
        }

        internal int GetInstanceID() => id;
        internal void SetActive(bool active) => activeInHierarchy = active;
        internal T AddComponent<T>() where T : SpriteRenderer, new()
        {
            var item = new T { gameObject = this };
            components.Add(typeof(T), item);
            return item;
        }
        internal SpriteRenderer GetComponent<T>() => components[typeof(T)];
    }

    internal class SpriteRenderer
    {
        internal GameObject gameObject;
        internal Transform transform => gameObject.transform;
        internal object sprite, sharedMaterial, color;
        internal bool enabled = true, forceRenderingOff, flipX, flipY;
        internal int sortingOrder, sortingLayerID, maskInteraction, block;
        internal bool FailRead;
        internal void GetPropertyBlock(MaterialPropertyBlock propertyBlock)
        {
            if (FailRead) throw new InvalidOperationException("test renderer read failure");
            propertyBlock.Value = block;
        }
        internal void SetPropertyBlock(MaterialPropertyBlock propertyBlock) => block = propertyBlock.Value;
    }
}
