using System.Buffers.Binary;
using System.IO.Compression;
using KingdomEnhancedMod;
using Policy = KingdomEnhancedMod.MetroOutpostPolicy;
using Sync = KingdomEnhancedMod.MetroOutpostSync;

int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    checks++;
}
Check(Policy.Price(MetroRole.Trooper) == 9 && Policy.Price(MetroRole.Engineer) == 8, "prices");
Check(Policy.Reload(false) == 2.2f && Policy.Reload(true) == 1.76f && Policy.MolotovCooldown(true) == 16, "supply");
Check(Policy.ShouldThrow(4, false) && Policy.ShouldThrow(1, true) && !Policy.ShouldThrow(3, false), "molotov");
Check(Policy.WireDamage(false) == 5 && Policy.WireDamage(true) == 25 && Policy.WireSpeed == .625f, "wire");
Check(!Policy.IsHeavyEnemyType(0) && !Policy.IsHeavyEnemyType(1) && !Policy.IsHeavyEnemyType(2) && !Policy.IsHeavyEnemyType(7) && !Policy.IsHeavyEnemyType(11) && !Policy.IsHeavyEnemyType(12) && !Policy.IsHeavyEnemyType(14), "ordinary enemies are light");
Check(Policy.IsHeavyEnemyType(3) && Policy.IsHeavyEnemyType(5) && Policy.IsHeavyEnemyType(6) && Policy.IsHeavyEnemyType(8) && Policy.IsHeavyEnemyType(9) && Policy.IsHeavyEnemyType(10), "heavy enemy types");
Check(Policy.CanLay(new(0, 0, 5), 6) && !Policy.CanLay(new(0, 0, 5), 5) && !Policy.CanLay(new(0, 10, -1), 7), "wire rebuild");
Check(Policy.IsWireResetByDay(new(0, 0, 30), 1) && !Policy.IsWireResetByDay(new(0, 0, 30), 30) && Policy.CanLay(new(0, 0, 30), 1), "new reign day reset");
Check(Policy.IsWireDisplaced(new(-22, 100, -1), -30, true) && !Policy.IsWireDisplaced(new(-31.6f, 100, -1), -30, true), "left wall expansion displaces wire");
Check(Policy.IsWireDisplaced(new(22, 0, 5), 30, false) && !Policy.IsWireDisplaced(new(31.6f, 0, 5), 30, false) && !Policy.IsWireDisplaced(new(0, 0, -1), 30, false), "right wall expansion displaces wire");
Check(Policy.RevealRows(.7f) == 1 && Policy.RevealRows(2.3f) == 72, "reveal endpoints");
int last = 1;
for (int i = 0; i < 160; i++)
{
    int revealed = Policy.RevealRows(.7f + i * .01f);
    Check(revealed >= last && revealed <= 72, "monotone reveal"); last = revealed;
}
Check(Policy.BurstShots(0) == 0 && Policy.BurstShots(.2f) == 1 && Policy.BurstShots(1f) == 5, "burst schedule");
Check(Policy.Animation(MetroRole.Trooper, MetroAction.Burst).Frames.Select(f => f.Frame).SequenceEqual(new[] { 18, 19, 20, 21, 22, 21, 23, 21, 22, 21, 20, 21, 24 }), "burst frames");
Check(Policy.Animation(MetroRole.Engineer, MetroAction.Weld).Frame(1f) >= 18, "weld loop");
Check(Policy.Animation(MetroRole.Engineer, MetroAction.Resupply).Frame(9) == 36, "resupply once");

var d = new MetroOutpostSaveDocument();
string c = Guid.NewGuid().ToString("N");
d.Campaigns.Add(c);
var island = new MetroOutpostSaveDocument.Island { X = 17.25f, Variant = Policy.Variant(c, 1), Breached = true };
d.Islands.Add((c, 1), island);
foreach (var role in Enum.GetValues<MetroRole>())
{
    for (int i = 0; i < Policy.Cap(role); i++)
        Check(Policy.Recruit(island.Units, role, out _), "recruit");
    Check(!Policy.Recruit(island.Units, role, out _), "cap");
    Check(island.Units.Count(u => u.Role == role && u.Left) == Policy.Cap(role) / 2, "balanced sides");
}
island.Units[0] = island.Units[0] with { HP = 2 };
island.Wire[0] = new(22, 75, -1); island.Wire[1] = new(-22, 0, 3);
string saved = d.Encode();
var loaded = MetroOutpostSaveDocument.Decode(saved);
Check(loaded.Encode() == saved, "save exact roundtrip");
Check(loaded.Depart(c, 1) && loaded.Voyage.Count == 4 && !loaded.Depart(c, 1), "voyage idempotent");
Check(loaded.Islands[(c, 1)].Units.Count == 2, "voyage deducted");
Check(!loaded.Arrive(c, 1) && loaded.Arrive(c, 2) && !loaded.Arrive(c, 2), "voyage arrival");
Check(loaded.Islands[(c, 2)].Units.Count == 4 && loaded.Voyage.Count == 0 && loaded.Islands[(c, 2)].Units.Any(u => u.HP == 2), "voyage carried and HP preserved");
loaded.DeleteIsland(c, 1); Check(!loaded.Islands.ContainsKey((c, 1)), "delete island");
loaded.Campaigns.Clear(); loaded.Prune(); Check(loaded.Islands.Count == 0, "delete campaign");
Check(MetroOutpostSaveDocument.Decode("schemaVersion=99").Islands.Count == 0, "unknown schema");

var rows = island.Units.Select(u => new Sync.Actor(u, MetroAction.Idle, 0, u.Left, true, 12)).ToArray();
var state = new Sync.State(1, 9, true, 17.25f, 2, 3.1f, new(MetroWireState.Intact, 22, 75), new(MetroWireState.Broken, -22, 0), rows);
byte[] packet = Sync.Encode(state);
Check(packet.Length <= 192 && Sync.TryDecode(packet, out var received) && received.Actors.SequenceEqual(rows) && received.X == state.X && received.Left == state.Left, "snapshot roundtrip");
Check(!Sync.TryDecode(packet[..^1], out _), "truncated packet");
Check(Sync.Encode(state with { Actors = new[] { rows[0], rows[0] } }) == null, "duplicate identity");
Check(Sync.Encode(state with { X = float.NaN }) == null, "invalid position");
Check(Sync.TryDecode(Sync.Encode(state with { HasSite = false, Breach = 0 }), out var carriedState) && !carriedState.HasSite, "carried units before outpost unlock");
var purchase = new Sync.Purchase(1, 5, MetroRole.Trooper);
Check(Sync.TryPurchase(Sync.Encode(purchase), out var p) && p == purchase, "purchase roundtrip");
var receipt = new Sync.Result(purchase, true);
Check(Sync.TryResult(Sync.Encode(receipt), out var r) && r == receipt, "receipt roundtrip");
var fx = new Sync.Fx(1, MetroFx.Molotov, 4, 5);
Check(Sync.TryFx(Sync.Encode(fx), out var f) && f == fx, "effect roundtrip");

var layouts = new (string Name, int W, int H, int Cols, int Rows, int[] Empty)[]
{
    ("MetroOutpostBuildingsAtlas",540,144,3,2,Array.Empty<int>()),
    ("MetroOutpostBreachFg",196,26,1,1,Array.Empty<int>()),
    ("MetroOutpostBreachDustAtlas",192,32,4,1,Array.Empty<int>()),
    ("MetroBarbedWireAtlas",108,18,3,1,Array.Empty<int>()),
    ("MetroMolotovProjAtlas",64,16,4,1,Array.Empty<int>()),
    ("MetroWeldingArcAtlas",64,16,4,1,Array.Empty<int>()),
    ("MetroResupplyIconAtlas",32,16,2,1,Array.Empty<int>()),
    ("MetroAssaultTrooperAtlas",416,312,8,6,new[]{38,39}),
    ("MetroFieldEngineerAtlas",416,312,8,6,Array.Empty<int>())
};
foreach (var l in layouts)
{
    var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", l.Name + ".png"));
    Check(bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), l.Name + " PNG");
    int width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)), height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
    Check(width == l.W && height == l.H && bytes[24] == 8 && bytes[25] == 6 && bytes[28] == 0, l.Name + " dimensions/RGBA");
    using var compressed = new MemoryStream();
    for (int at = 8; at + 12 <= bytes.Length;)
    {
        int n = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at));
        if (bytes.AsSpan(at + 4, 4).SequenceEqual("IDAT"u8)) compressed.Write(bytes, at + 8, n);
        at += 12 + n;
    }
    compressed.Position = 0;
    using var z = new ZLibStream(compressed, CompressionMode.Decompress);
    int stride = width * 4;
    var pixels = new byte[stride * height]; var row = new byte[stride];
    for (int y = 0; y < height; y++)
    {
        int filter = z.ReadByte(); z.ReadExactly(row);
        Check(filter >= 0 && filter <= 4, l.Name + " PNG filter");
        for (int x = 0; x < stride; x++)
        {
            int a = x >= 4 ? pixels[y * stride + x - 4] : 0, b = y > 0 ? pixels[(y - 1) * stride + x] : 0, c0 = y > 0 && x >= 4 ? pixels[(y - 1) * stride + x - 4] : 0;
            int prediction = filter switch { 0 => 0, 1 => a, 2 => b, 3 => (a + b) / 2, 4 => Paeth(a, b, c0), _ => 0 };
            pixels[y * stride + x] = unchecked((byte)(row[x] + prediction));
        }
    }
    int fw = width / l.Cols, fh = height / l.Rows;
    for (int frame = 0; frame < l.Cols * l.Rows; frame++)
    {
        bool clear = false, visible = false;
        for (int y = frame / l.Cols * fh; y < (frame / l.Cols + 1) * fh; y++)
            for (int x = frame % l.Cols * fw; x < (frame % l.Cols + 1) * fw; x++)
            {
                byte alpha = pixels[y * stride + x * 4 + 3]; clear |= alpha == 0; visible |= alpha > 0;
            }
        Check(clear && visible != l.Empty.Contains(frame), l.Name + " frame " + frame + " alpha");
    }
    Console.WriteLine($"PASS {l.Name} {width}x{height} RGBA {l.Cols * l.Rows - l.Empty.Length}/{l.Cols * l.Rows} frames");
}
Console.WriteLine($"PASS {checks} metro outpost assertions");
static int Paeth(int a, int b, int c)
{
    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
    return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
}
