using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using KingdomEnhancedMod;

internal static class Program
{
    private const string SaveFile = "global-v35";
    private const string Scope = "epoch-中文😀";
    private static readonly string ProofEpoch = new string('e', 64);
    private const string ShieldGuid = "49dc673b-f4f4-4635-8cc2-2f99a455e7b9";
    private const string PaidId = "Archer--0";

    public static void Main()
    {
        string directory = Path.Combine(Path.GetTempPath(), "save-perf-552-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            Differential();
            Console.WriteLine("PASS bit-exact fingerprints and fail-closed differential cases");
            SaveScopes();
            Console.WriteLine("PASS shared serialization, canonical buffer ownership and nested scope isolation");
            NativeCases(directory);
            Console.WriteLine("PASS native extraction precedence, proof scanning and verified pairing");
            Benchmark(directory, 6_800_000);
            Benchmark(directory, 18_900_000);
            Console.WriteLine("PASS save pipeline allocation reduction >= 80% on both workloads");
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Equal<T>(T expected, T actual, string message)
        => Require(EqualityComparer<T>.Default.Equals(expected, actual), $"{message}: expected {expected}, got {actual}");

    private static (Type Type, string Reason) ExceptionOf(Action action)
    {
        try { action(); return (null, null); }
        catch (Exception e) { return (e.GetType(), e is JsonException ? null : e.Message); }
    }

    private static void Parity<T>(Func<T> old, Func<T> current, string label)
    {
        T expected = default, actual = default;
        var oldException = ExceptionOf(() => expected = old());
        var currentException = ExceptionOf(() => actual = current());
        Equal(oldException, currentException, label + " exception");
        if (oldException.Type != null) return;
        if (expected is byte[] bytes && actual is byte[] other)
            Require(bytes.AsSpan().SequenceEqual(other), label + " canonical bytes");
        else Equal(expected, actual, label);
    }

    private static void Differential()
    {
        const string literal = """
            {
              "playTimeDays": { "ignored": [0, null] },
              "land": 1,
              "objects": [{"data":"{\"payload\":\"中文😀<script>&'+\\/\"}", "esc":"\"\\\/\b\f\n\r\t\u0000"}],
              "nums": [1.0, -0, 1e5, 1E+05, 0.500000, 3.141592653589793, -42],
              "nested": {"中文😀":"<script>&'+","playTimeDays":17,"land":8,"a":true,"a":false},
              "lastPlayedTimeDays": 87, "_islandTimePlayed": 91,
              "emptyObj": {}, "emptyArr": [], "null": null
            }
            """;
        string escaped = literal.Replace("中文😀", """\u4e2d\u6587\ud83d\ude00""");
        string noClocks = literal.Replace("""  "playTimeDays": { "ignored": [0, null] },""", "")
            .Replace("""  "lastPlayedTimeDays": 87, "_islandTimePlayed": 91,""", "");
        foreach (string variant in new[] { escaped, noClocks })
            Equal(HeroRecruitmentFingerprint.Hash(literal, Scope), HeroRecruitmentFingerprint.Hash(variant, Scope),
                "unicode and clocks normalize identically");
        string nested63 = """{"x":""" + new string('[', 63) + "0" + new string(']', 63) + "}";
        string nested64 = """{"x":""" + new string('[', 64) + "0" + new string(']', 64) + "}";
        string largeToken = "{\"x\":\"" + new string('x', 80_000) + "\\t\\\"é\"}";
        string largeCanonical = """{"a":[""" + string.Join(',', Enumerable.Repeat("\"nested\\n中文\"", 12_000)) + "]}";
        string[] cases =
        {
            literal, escaped, noClocks, "{}", """{"_islandTimePlayed":0,"\u006cand":1}""",
            """{"x":{"land":1}}""", """{"land":0}""", """{"land":2}""", """{"land":1.0}""",
            """{"land":01}""", """{"land":+1}""", """{"land":1e0}""", """{"land":-0}""",
            """{"land":1,"\u006cand":1}""", """{"x":1,"\u0078":2}""",
            """{"land":{"nested":1}}""", """{"land":[1]}""",
            """{"playTimeDays":0,"playTimeDays":1}""", """{"a":1,"a":2} x""",
            null, "", " ", "[]", "42", "null", """{"a":""", "{} x", "{}{}", "\uFEFF{}",
            """{"a":"\uD800"}""", """{"a":"\uDC00"}""", """{"a":"\uDC00"} x""",
            "\uD800", nested63, nested64, largeToken, largeCanonical
        };
        for (int i = 0; i < cases.Length; i++)
        {
            string json = cases[i];
            string label = "case " + i;
            Parity(() => OldHero.Hash(json, Scope), () => HeroRecruitmentFingerprint.Hash(json, Scope), label + " Hero");
            Parity(() => OldMusketeer.IslandHash(json, Scope), () => MusketeerArchive.IslandHash(json, Scope), label + " Musketeer");
            Parity(() => OldKnight.Normalized(json, Scope), () => KnightIdentityFingerprint.Normalized(json, Scope), label + " Knight");
            Parity(() => OldKnight.NormalizedPayload(json), () => KnightIdentityFingerprint.NormalizedPayload(json), label + " Knight payload");
            Parity(() => OldShield.Hash(ShieldGuid, 2, 1, json), () => HeavyShieldSnapshotFingerprint.Hash(ShieldGuid, 2, 1, json), label + " HeavyShield");
            Parity(() => OldShield.HashProjectedLandZero(ShieldGuid, 2, 1, json),
                () => HeavyShieldSnapshotFingerprint.HashProjectedLandZero(ShieldGuid, 2, 1, json), label + " HeavyShield projected");
            Parity(() => OldMusketeer.IslandHashPreimage(json, Scope, 1), () => MusketeerArchive.IslandHashPreimage(json, Scope, 1), label + " preimage");
            if (json == null || json == "\uD800") continue;
            byte[] utf8 = Encoding.UTF8.GetBytes(json);
            Parity(() => OldMusketeer.IslandHash(json, Scope), () => MusketeerArchive.IslandHashUtf8(utf8, Scope), label + " Musketeer UTF-8");
            Parity(() => OldMusketeer.IslandHashPreimage(json, Scope, 1),
                () => MusketeerArchive.IslandHashPreimageUtf8(utf8, Scope, 1), label + " UTF-8 preimage");
        }

        foreach (var (guid, challenge, land) in new[] { ((string)null, 0, 0), (ShieldGuid.ToUpperInvariant(), 0, 0),
                     (ShieldGuid, -1, 1), (ShieldGuid, 0, -1), (ShieldGuid, 0, 0) })
        {
            Parity(() => OldShield.Hash(guid, challenge, land, literal),
                () => HeavyShieldSnapshotFingerprint.Hash(guid, challenge, land, literal), "HeavyShield argument validation");
            Parity(() => OldShield.HashProjectedLandZero(guid, challenge, land, literal),
                () => HeavyShieldSnapshotFingerprint.HashProjectedLandZero(guid, challenge, land, literal), "HeavyShield projection argument validation");
        }
        Parity(() => OldKnight.Normalized(literal, null), () => KnightIdentityFingerprint.Normalized(literal, null), "Knight null context");
    }

    private static void SaveScopes()
    {
        IntPtr first = new(11), second = new(22);
        string raw = new string("""{"land":1,"objects":[],"x":"中文"}""".AsSpan());
        int calls = 0;
        string Serialize() { calls++; return raw; }
        IslandSaveJsonScope.GetOrSerialize(first, Serialize);
        IslandSaveJsonScope.GetOrSerialize(first, Serialize);
        Equal(2, calls, "serialization outside a save");
        var outer = IslandSaveJsonScope.Enter();
        try
        {
            Equal(OldHero.Hash(raw, Scope), HeroRecruitmentFingerprint.Hash(IslandSaveJsonScope.GetOrSerialize(first, Serialize), Scope), "Hero scope");
            byte[] canonical = outer.CanonicalBuffer;
            Require(canonical != null, "first fingerprint created pooled canonical bytes");
            Equal(OldKnight.Normalized(raw, Scope), KnightIdentityFingerprint.Normalized(IslandSaveJsonScope.GetOrSerialize(first, Serialize), Scope), "Knight scope");
            Equal(OldMusketeer.IslandHash(raw, Scope), MusketeerArchive.IslandHash(IslandSaveJsonScope.GetOrSerialize(first, Serialize), Scope), "Musketeer scope");
            Equal(OldShield.Hash(ShieldGuid, 2, 1, raw),
                HeavyShieldSnapshotFingerprint.Hash(ShieldGuid, 2, 1, IslandSaveJsonScope.GetOrSerialize(first, Serialize)), "HeavyShield scope");
            Require(ReferenceEquals(canonical, outer.CanonicalBuffer), "all four domains shared one canonical buffer");
            Equal(3, calls, "one serialization in outer save");
            var inner = IslandSaveJsonScope.Enter();
            try
            {
                try
                {
                    Require(!IslandSaveJsonScope.TryGetCanonical(raw, out _), "nested save starts empty");
                    IslandSaveJsonScope.GetOrSerialize(first, Serialize);
                    HeroRecruitmentFingerprint.Hash(raw, Scope);
                    Require(!ReferenceEquals(inner.CanonicalBuffer, canonical), "nested buffer is independent");
                    IslandSaveJsonScope.GetOrSerialize(second, () => """{"land":2}""");
                    Require(!inner.HasCanonical && inner.CanonicalBuffer == null, "new pointer releases old buffer");
                    Require(!IslandSaveJsonScope.TryGetCanonical(raw, out _), "new pointer never sees old canonical bytes");
                    throw new InvalidOperationException("synthetic save failure");
                }
                finally { IslandSaveJsonScope.Exit(inner); }
            }
            catch (InvalidOperationException e) when (e.Message == "synthetic save failure") { }
            IslandSaveJsonScope.Exit(inner);
            Require(inner.Disposed && inner.RawJson == null && inner.CanonicalBuffer == null, "nested scope cleared after failure");
            Equal(raw, IslandSaveJsonScope.GetOrSerialize(first, Serialize), "outer scope restored");
            Equal(4, calls, "outer serialization survives reentrant save");
            Require(IslandSaveJsonScope.TryGetCanonical(raw, out _), "outer canonical survives reentrant save");
        }
        finally { IslandSaveJsonScope.Exit(outer); }
        Require(outer.Disposed && outer.CanonicalBuffer == null && !IslandSaveJsonScope.TryGetCanonical(raw, out _), "outer scope released");
        IslandSaveJsonScope.GetOrSerialize(first, Serialize);
        Equal(5, calls, "no cross-save reuse");
    }

    private static string Prefs(string raw)
        => """{"srzEntries":[{"key":""" + JsonSerializer.Serialize(MusketeerNativeArchive.Key)
            + ""","val":""" + JsonSerializer.Serialize(raw) + "}]}";

    private static string RightsDocument(string file, MusketeerArchive archive)
    {
        Require(MusketeerNativeArchive.TryEncode(file, archive, out string raw, out string reason), "encode rights " + reason);
        return raw;
    }

    private static string ProofDocument(string island, int campaign, int challenge, int land, IntPtr owner,
        out MusketeerNativeSave.RightsSnapshot rights)
    {
        var archive = new MusketeerArchive();
        string context = MusketeerArchive.ContextKey(SaveFile, campaign, challenge, land);
        string hash = MusketeerArchive.IslandHash(island, ProofEpoch);
        var paid = new MusketeerCareer { Id = Guid.NewGuid(), Kind = MusketeerCareer.KindUnit, NativeId = PaidId };
        Require(archive.ConfirmBaseline(ProofEpoch, hash, new[] { paid }) && archive.EnsureContext(context, ProofEpoch, true), "create proof");
        string raw = RightsDocument(SaveFile, archive);
        rights = new MusketeerNativeSave.RightsSnapshot
        {
            Protected = true, DocumentRaw = raw, CatalogReadable = true,
            Campaigns = challenge == 0 ? new[] { owner } : Array.Empty<IntPtr>(),
            Challenges = challenge != 0 ? new[] { owner } : Array.Empty<IntPtr>(),
            Proofs = new[] { new MusketeerNativeSave.FrozenProof
            {
                Context = context, Epoch = ProofEpoch, Hash = hash, Campaign = campaign, Challenge = challenge, Land = land, Owner = owner
            } }
        };
        return raw;
    }

    private static void NativeCases(string dir)
    {
        string raw = RightsDocument(SaveFile, new MusketeerArchive());
        string prefs = Prefs(raw);
        string before = "{\"prefs\":" + prefs + ",\"campaigns\":[]}";
        string after = "{\"campaigns\":[],\"prefs\":" + prefs + "}";
        foreach (string json in new[] { before, after })
        {
            Require(MusketeerNativeArchive.TryExtractDocument(Gzip(json), SaveFile, out string extracted,
                out _, out _, out _, out string reason), "order-independent extraction " + reason);
            Equal(raw, extracted, "exact native payload");
        }
        foreach (var (json, expected) in new (string, string)[]
        {
            ("""{ "prefs":null,"campaigns":[}""", "json"),
            ("""{ "prefs":{"srzEntries":[{}]}}{}""", "json"),
            ("""{ "prefs":{"srzEntries":[{"key":"x","val":"\uD800"}]}} x""", "json"),
            ("""{ "prefs":{"srzEntries":[{"key":"x","val":"\uD800"}]},"x":1,"x":2}""", "root"),
            ("""{ "prefs":false, "x":1, "\u0078":2}""", "root"),
            ("""{ "prefs":{"srzEntries":[{}]},"x":1,"x":2}""", "root"),
            ("""{ "prefs":{"srzEntries":[{}],"x":1,"x":2}}""", "prefs"),
            ("""{ "prefs":{"srzEntries":[{"key":"unrelated","val":"ok"},{"key":"bad"}]}}""", "entry"),
            ("""{ "prefs":{"srzEntries":null}}""", "entries"),
            ("""{ "prefs":{"srzEntries":[]}}""", "native-key-missing")
        })
        {
            Require(!MusketeerNativeArchive.TryExtractDocument(Gzip(json), SaveFile, out _, out _, out _, out bool unsupported,
                out string reason) && !unsupported, "structural error rejected");
            Equal(expected, reason, "native extraction precedence");
        }

        const string island = """{"land":1,"objects":[{"data":"{\"coins\":4}","prefabPath":"Prefabs/Characters/Archer","uniqueID":"Archer--0"}]}""";
        string challengeRaw = ProofDocument(island, -1, 7, 1, new IntPtr(19), out var rights);
        string entry = """{"_islands":[{},ISLAND],"challengeId":7}""".Replace("ISLAND", island);
        string proofPrefs = ",\"prefs\":" + Prefs(challengeRaw) + "}";
        foreach (var (catalog, expected) in new (string, string)[]
        {
            ("""{"campaigns":[],"challenges":[""" + entry + "]", null),
            ("""{"campaigns":[""" + entry + """],"challenges":[]""", null),
            ("""{"campaigns":[""" + entry + """],"challenges":[""" + entry + "]", MusketeerNativeSave.ReasonCatalogInconsistent),
            ("""{"challenges":[""" + entry.Replace("\"challengeId\":7", "\"challengeId\":7,\"_islands\":null") + "]",
                MusketeerNativeSave.ReasonCatalogInconsistent)
        })
        {
            Require(MusketeerNativeSave.TryExtractAndValidate(Gzip(catalog + proofPrefs), SaveFile, rights, out _, out _, out _,
                out _, out string extractReason, out string failure), "native proof extraction " + extractReason);
            Equal(expected, failure, "challenge ID after islands and uniqueness");
        }

        byte[] padding = new byte[1024];
        new Random(552).NextBytes(padding);
        byte[] native = Gzip(after.Insert(after.Length - 1, ",\"padding\":"
            + JsonSerializer.Serialize(Convert.ToBase64String(padding))));
        string path = Path.Combine(dir, "verified-pair.json");
        Require(MusketeerNativeArchive.TryExtractDocument(native, SaveFile, out _, out _, out byte[] archiveBytes, out _, out _), "pair candidate");
        Require(MusketeerPairedBackup.SaveVerified(path, SaveFile, native, archiveBytes, out string pairReason), "write verified pair " + pairReason);
        byte[] first = File.ReadAllBytes(path);
        using (var parsed = JsonDocument.Parse(first))
            Require(Convert.FromBase64String(parsed.RootElement.GetProperty("native").GetString()).AsSpan().SequenceEqual(native), "raw base64 round trip");
        string base64 = Convert.ToBase64String(native);
        Require(base64.Contains('+') && Encoding.UTF8.GetString(first).Contains(base64, StringComparison.Ordinal),
            "WriteBase64String uses unescaped standard base64");
        File.SetLastWriteTimeUtc(path, new DateTime(2020, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        DateTime stamp = File.GetLastWriteTimeUtc(path);
        Require(MusketeerPairedBackup.SaveVerified(path, SaveFile, native, archiveBytes, out pairReason), "cached identical pair " + pairReason);
        Require(stamp == File.GetLastWriteTimeUtc(path) && !File.Exists(path + ".bak") && first.AsSpan().SequenceEqual(File.ReadAllBytes(path)),
            "identical cached pair is never rewritten or rotated");
        string uncachedPath = Path.Combine(dir, "uncached-pair.json");
        File.WriteAllBytes(uncachedPath, first);
        File.SetLastWriteTimeUtc(uncachedPath, stamp);
        Require(MusketeerPairedBackup.SaveVerified(uncachedPath, SaveFile, native, archiveBytes, out pairReason), "identical pair after restart " + pairReason);
        Require(stamp == File.GetLastWriteTimeUtc(uncachedPath) && !File.Exists(uncachedPath + ".bak"),
            "identical uncached pair is never rewritten or rotated");

        void Refused(byte[] unexpected, string reason)
        {
            File.WriteAllBytes(path, unexpected);
            Require(!MusketeerPairedBackup.SaveVerified(path, SaveFile, native, archiveBytes, out string got), "unrecognized primary refused");
            Equal(reason, got, "primary refusal reason");
            Require(unexpected.AsSpan().SequenceEqual(File.ReadAllBytes(path)) && !File.Exists(path + ".bak"), "refusal preserves pair");
        }

        Refused(Encoding.UTF8.GetBytes("{\"version\":2,\"unknown\":true}"), "pair-version");
        Refused(Encoding.UTF8.GetBytes("{\"version\":2,\"unknown\":true} x"), "pair-json");
        Refused(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(first).Replace(base64, "A!==", StringComparison.Ordinal)), "pair-native");
        const string OtherFile = "global-v36";
        byte[] foreign = Gzip("{\"prefs\":" + Prefs(RightsDocument(OtherFile, new MusketeerArchive())) + "}");
        string foreignPath = Path.Combine(dir, "foreign-pair.json");
        Require(MusketeerPairedBackup.Save(foreignPath, OtherFile, foreign, out pairReason), "write foreign pair " + pairReason);
        Refused(File.ReadAllBytes(foreignPath), "pair-file");
    }

    private static byte[] Gzip(string json) => Gzip(Encoding.UTF8.GetBytes(json));

    private static byte[] Gzip(ReadOnlySpan<byte> json)
    {
        using var bytes = new MemoryStream();
        using (var gzip = new GZipStream(bytes, CompressionLevel.Fastest, leaveOpen: true)) gzip.Write(json);
        return bytes.ToArray();
    }

    private static string RealisticIsland(int budget, int land)
    {
        const string rowTemplate = """
            {"name":"Kingdom archer","parentObject":{"linkedObjectID":""},"hierarchyPath":"Level/GameLayer/",
            "prefabPath":"Prefabs/Characters/Archer","uniqueID":"Archer--@","mode":0,"createOrder":@,"linkOrder":0,
            "netID":@,"crpcType":1,"localPosition":{"x":@.125,"y":0.8958651,"z":1.2572586},
            "localScale":{"x":-1.0,"y":1.10000002,"z":1.0},"componentData2":[
            {"name":"Wallet","type":"WalletData","data":"{\"coins\":4,\"gems\":0,\"usesCurrencySystem\":true,\"currency\":{\"Coins\":4,\"Gems\":0,\"Crown\":0}}"},
            {"name":"Archer","type":"ArcherData","data":"{\"assignedSide\":1,\"assignedWall\":{\"linkedObjectID\":\"Wall--@\"},\"readiness\":0}"},
            {"name":"Damageable","type":"DamageableData","data":"{\"hitPoints\":12,\"invulnerable\":false}"}]}
            """;
        string row = rowTemplate.Replace("\n", "", StringComparison.Ordinal);
        var json = new StringBuilder(budget + row.Length);
        json.Append("{\"land\":").Append(land).Append(",\"playTimeDays\":42.125,\"lastPlayedTimeDays\":41.25,\"objects\":[");
        for (int id = 0; json.Length < budget; id++)
        {
            if (id > 0) json.Append(',');
            json.Append(row.Replace("@", id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
        }
        return json.Append("]}").ToString();
    }

    private static byte[] GlobalFixture(int budget, string target, string raw)
    {
        using var plain = new MemoryStream(budget + 16_384);
        using (var writer = new Utf8JsonWriter(plain, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("campaigns");
            writer.WriteStartArray();
            for (int campaign = 0; campaign < 4; campaign++)
            {
                writer.WriteStartObject();
                writer.WriteNumber("challengeId", 0);
                writer.WritePropertyName("_islands");
                writer.WriteStartArray();
                for (int land = 0; land < 4; land++)
                {
                    string island = campaign == 0 && land == 0 ? target : RealisticIsland((budget - target.Length) / 15, land);
                    writer.WriteRawValue(island, skipInputValidation: true);
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WritePropertyName("challenges");
            writer.WriteStartArray();
            writer.WriteEndArray();
            writer.WritePropertyName("prefs");
            writer.WriteRawValue(Prefs(raw));
            writer.WriteEndObject();
        }
        return plain.ToArray();
    }

    private static (long Bytes, double Ms) Measure(Action pipeline)
    {
        long start = GC.GetTotalAllocatedBytes(true);
        var timer = Stopwatch.StartNew();
        pipeline();
        return (GC.GetTotalAllocatedBytes(true) - start, timer.Elapsed.TotalMilliseconds);
    }

    private static void Benchmark(string dir, int budget)
    {
        string target = RealisticIsland(budget / 5, 0);
        string raw = ProofDocument(target, 0, 0, 0, new IntPtr(99), out var rights);
        byte[] plain = GlobalFixture(budget, target, raw);
        byte[] native = Gzip(plain);
        string diskPath = Path.Combine(dir, SaveFile);
        string oldPair = Path.Combine(dir, "old-" + budget);
        string newPair = Path.Combine(dir, "new-" + budget);
        File.WriteAllBytes(diskPath, native);
        IntPtr pointer = new(99);

        void Before()
        {
            OldHero.Hash(target, Scope);
            OldMusketeer.IslandHash(target, Scope);
            OldKnight.Normalized(target, Scope);
            OldShield.Hash(ShieldGuid, 0, 0, target);
            byte[] disk = null, archiveBytes = null;
            for (int pass = 0; pass < 4; pass++)
            {
                if (pass == 2) disk = File.ReadAllBytes(diskPath);
                using var document = JsonDocument.Parse(OldDecompress(pass < 2 ? native : disk, verifyTrailer: (pass & 1) == 0));
                if ((pass & 1) == 0)
                {
                    string docRaw = document.RootElement.GetProperty("prefs").GetProperty("srzEntries")[0].GetProperty("val").GetString();
                    Require(MusketeerNativeArchive.TryParseDocument(SaveFile, docRaw, out _, out archiveBytes, out _, out _), "old extraction");
                }
                else
                {
                    string island = document.RootElement.GetProperty("campaigns")[0].GetProperty("_islands")[0].GetRawText();
                    Equal(rights.Proofs[0].Hash, OldMusketeer.IslandHash(island, ProofEpoch), "old proof");
                }
            }
            OldPairSave(oldPair, disk, archiveBytes);
        }

        void After()
        {
            var scope = IslandSaveJsonScope.Enter();
            try
            {
                HeroRecruitmentFingerprint.Hash(IslandSaveJsonScope.GetOrSerialize(pointer, () => target), Scope);
                MusketeerArchive.IslandHash(IslandSaveJsonScope.GetOrSerialize(pointer, () => target), Scope);
                KnightIdentityFingerprint.Normalized(IslandSaveJsonScope.GetOrSerialize(pointer, () => target), Scope);
                HeavyShieldSnapshotFingerprint.Hash(ShieldGuid, 0, 0, IslandSaveJsonScope.GetOrSerialize(pointer, () => target));
            }
            finally { IslandSaveJsonScope.Exit(scope); }
            Require(MusketeerNativeSave.TryExtractAndValidate(native, SaveFile, rights, out _, out _, out byte[] archiveBytes,
                out _, out string extract, out string failure) && failure == null, "new extraction and proof " + (extract ?? failure));
            byte[] disk = File.ReadAllBytes(diskPath);
            Require(SHA256.HashData(native).AsSpan().SequenceEqual(SHA256.HashData(disk)), "disk readback");
            Require(MusketeerPairedBackup.SaveVerified(newPair, SaveFile, disk, archiveBytes, out string why), "new pair " + why);
        }

        // Warm JIT and rentals, and establish the primary before measuring an identical save.
        Before();
        After();
        var old = Measure(Before);
        var current = Measure(After);
        double reduced = 100 * (1 - (double)current.Bytes / old.Bytes);
        Console.WriteLine(FormattableString.Invariant(
            $"BENCH global-v35 {plain.Length / 1_000_000d:F2} MB: before {old.Bytes:N0} bytes / {old.Ms:F1} ms; after {current.Bytes:N0} bytes / {current.Ms:F1} ms; allocation reduction {reduced:F2}%"));
        Require(reduced >= 80, "allocation reduction fell below 80%");
    }

    private static byte[] OldDecompress(byte[] input, bool verifyTrailer)
    {
        using var compressed = new MemoryStream(input, writable: false);
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        using var plain = new MemoryStream();
        byte[] chunk = new byte[81920];
        int read;
        uint crc = uint.MaxValue;
        while ((read = gzip.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (verifyTrailer)
                for (int i = 0; i < read; i++) crc = CrcTable[(crc ^ chunk[i]) & 255] ^ (crc >> 8);
            plain.Write(chunk, 0, read);
        }
        if (verifyTrailer)
        {
            Equal(BinaryPrimitives.ReadUInt32LittleEndian(input.AsSpan(input.Length - 8)), ~crc, "old gzip CRC");
            Equal(BinaryPrimitives.ReadUInt32LittleEndian(input.AsSpan(input.Length - 4)), (uint)plain.Length, "old gzip ISIZE");
        }
        return plain.ToArray();
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(index =>
    {
        uint value = (uint)index;
        for (int bit = 0; bit < 8; bit++) value = (value & 1) == 0 ? value >> 1 : (value >> 1) ^ 0xEDB88320u;
        return value;
    }).ToArray();

    private static void OldPairSave(string path, byte[] native, byte[] archive)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteString("file", SaveFile);
            writer.WriteString("nativeSha256", Convert.ToHexString(SHA256.HashData(native)).ToLowerInvariant());
            writer.WriteString("archiveSha256", Convert.ToHexString(SHA256.HashData(archive)).ToLowerInvariant());
            writer.WriteString("native", Convert.ToBase64String(native));
            writer.WriteEndObject();
        }
        byte[] bytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(stream.ToArray()));
        string temp = path + ".tmp";
        using (var output = File.Create(temp)) { output.Write(bytes); output.Flush(true); }
        if (File.Exists(path)) File.Replace(temp, path, path + ".bak", true);
        else File.Move(temp, path);
        Require(bytes.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "old pair readback");
    }

    // Pre-#552 reference, copied from the production implementation.
    private static class OldHero
    {
        internal static string Hash(string json, string scope)
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException("island object required");
            using var stream = new MemoryStream();
            var names = new HashSet<string>(StringComparer.Ordinal);
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (!names.Add(property.Name)) throw new FormatException("duplicate island property");
                    if (property.Name is "playTimeDays" or "lastPlayedTimeDays" or "_islandTimePlayed") continue;
                    property.WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(Encoding.UTF8.GetBytes("hero-island-objects-v2\n" + scope + "\n"));
            CanonicalHashBuffer.AppendTo(hash, stream);
            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }
    }

    // Pre-#552 reference, copied from the production implementation.
    private static class OldMusketeer
    {
        internal static string IslandHash(string json, string scope)
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException("island object required");
            using var stream = new MemoryStream();
            var names = new HashSet<string>(StringComparer.Ordinal);
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (!names.Add(property.Name)) throw new FormatException("duplicate island property");
                    if (property.Name is "playTimeDays" or "lastPlayedTimeDays" or "_islandTimePlayed") continue;
                    property.WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(Encoding.UTF8.GetBytes("musketeer-island-objects-v2\n" + scope + "\n"));
            CanonicalHashBuffer.AppendTo(hash, stream);
            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }

        // Read-only compatibility preimage for a caller-proven positional slot. Only a unique
        // top-level `land` integer token equal to that slot (> 0) is rewritten to `0`; every other
        // byte is preserved verbatim. This is a bounded fingerprint-equivalence policy for snapshots
        // the native loader rewrote from land 0 to the requested slot - it does not prove that such a
        // rewrite happened, it is never output to any document, and it never produces a Save/Stage
        // hash. Duplicate top-level land, nested substitutes, signs, fractions, exponents and leading
        // zeros all yield no preimage.
        internal static string IslandHashPreimage(string json, string scope, int slot)
        {
            if (string.IsNullOrEmpty(json) || slot <= 0) return null;
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = 64 });
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
                int depth = 1, landCount = 0, start = -1, length = 0;
                while (reader.Read())
                {
                    switch (reader.TokenType)
                    {
                        case JsonTokenType.StartObject:
                        case JsonTokenType.StartArray:
                            depth++;
                            break;
                        case JsonTokenType.EndObject:
                        case JsonTokenType.EndArray:
                            if (--depth < 0) return null;
                            break;
                        case JsonTokenType.PropertyName:
                            if (depth != 1 || !reader.ValueTextEquals("land")) break;
                            if (++landCount != 1) return null;
                            if (!reader.Read() || reader.TokenType != JsonTokenType.Number) return null;
                            var span = reader.ValueSpan;
                            if (span.Length < 1 || span.Length > 10) return null;
                            long value = 0;
                            for (int i = 0; i < span.Length; i++)
                            {
                                byte digit = span[i];
                                if (digit < (byte)'0' || digit > (byte)'9') return null;              // sign/fraction/exponent
                                if (i == 0 && digit == (byte)'0' && span.Length != 1) return null;    // leading zero
                                value = value * 10 + (digit - (byte)'0');
                                if (value > int.MaxValue) return null;
                            }
                            if (value != slot) return null;
                            start = checked((int)reader.TokenStartIndex);
                            length = span.Length;
                            break;
                    }
                }
                if (landCount != 1 || start < 0) return null;
                byte[] projected = new byte[bytes.Length - length + 1];
                Array.Copy(bytes, 0, projected, 0, start);
                projected[start] = (byte)'0';
                Array.Copy(bytes, start + length, projected, start + 1, bytes.Length - start - length);
                return IslandHash(Encoding.UTF8.GetString(projected), scope);
            }
            catch (Exception) { return null; }
        }
    }

    // Pre-#552 reference, copied from the production implementation.
    private static class OldShield
    {
        private const string Domain = "heavy-shield-island-objects-v3";

        // Canonical input contract: guid must be canonical "D", challenge/land >= 0, the island
        // JSON must be an object without duplicate top-level properties. Everything invalid
        // throws FormatException; callers already treat that as fail-closed.
        internal static string Hash(string guid, int challenge, int land, string rawIslandJson)
            => Hash(guid, challenge, land, rawIslandJson, projectLandZero: false);

        // Cold-load compatibility for an exact land normalization. Keep the real
        // slot in the hash domain, projecting only its top-level JSON land value.
        internal static string HashProjectedLandZero(string guid, int challenge, int land, string rawIslandJson)
            => land > 0 ? Hash(guid, challenge, land, rawIslandJson, projectLandZero: true) : null;

        private static string Hash(string guid, int challenge, int land, string rawIslandJson,
            bool projectLandZero)
        {
            if (guid == null || !Guid.TryParseExact(guid, "D", out var parsed)
                || guid != parsed.ToString("D"))
                throw new FormatException("guid");
            if (challenge < 0) throw new FormatException("challenge");
            if (land < 0) throw new FormatException("land");
            if (string.IsNullOrEmpty(rawIslandJson)) throw new FormatException("island");
            JsonDocument document;
            try { document = JsonDocument.Parse(rawIslandJson); }
            catch (JsonException) { throw new FormatException("island json"); }
            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new FormatException("island object required");
                using var stream = new MemoryStream();
                var names = new HashSet<string>(StringComparer.Ordinal);
                bool projected = false;
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();
                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        if (!names.Add(property.Name)) throw new FormatException("duplicate island property");
                        // Exactly the three island play-time clocks may still advance between the
                        // island snapshot and the global write; everything else participates.
                        if (property.Name is "playTimeDays" or "lastPlayedTimeDays" or "_islandTimePlayed") continue;
                        if (projectLandZero && property.Name == "land"
                            && property.Value.ValueKind == JsonValueKind.Number
                            && property.Value.TryGetInt32(out int nativeLand) && nativeLand == land)
                        {
                            writer.WriteNumber("land", 0);
                            projected = true;
                        }
                        else property.WriteTo(writer);
                    }
                    writer.WriteEndObject();
                }
                if (projectLandZero && !projected) return null;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                hash.AppendData(Encoding.UTF8.GetBytes(Domain + "\n" + guid + "\n"
                    + challenge.ToString(CultureInfo.InvariantCulture) + "\n"
                    + land.ToString(CultureInfo.InvariantCulture) + "\n"));
                CanonicalHashBuffer.AppendTo(hash, stream);
                return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }
        }
    }

    // Pre-#552 reference, copied from the production implementation.
    private static class OldKnight
    {
        private const string NormalizedContextPrefix = "knight-normalized-v2\n";

        internal static string Normalized(string rawSnapshot, string context)
        {
            if (rawSnapshot == null) throw new ArgumentNullException(nameof(rawSnapshot));
            if (context == null) throw new ArgumentNullException(nameof(context));
            return NormalizedFromPayload(NormalizedPayload(rawSnapshot), context);
        }

        /// <summary>过滤后的 payload 字节（每个 rawJson 只解析/重写一次，供多 scope 复用）。</summary>
        internal static byte[] NormalizedPayload(string rawSnapshot)
        {
            if (rawSnapshot == null) throw new ArgumentNullException(nameof(rawSnapshot));
            using (JsonDocument document = JsonDocument.Parse(rawSnapshot))
            {
                if (document.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException("island object required");
                using (MemoryStream stream = new MemoryStream())
                {
                    HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
                    using (Utf8JsonWriter writer = new Utf8JsonWriter(stream))
                    {
                        writer.WriteStartObject();
                        foreach (JsonProperty property in document.RootElement.EnumerateObject())
                        {
                            if (!names.Add(property.Name)) throw new FormatException("duplicate island property");
                            if (property.Name is "playTimeDays" or "lastPlayedTimeDays" or "_islandTimePlayed") continue;
                            property.WriteTo(writer);
                        }
                        writer.WriteEndObject();
                    }
                    return stream.ToArray();
                }
            }
        }

        /// <summary>已过滤 payload 的时钟无关指纹（迁移扫描每个 scope 复用，不重复解析 JSON）。</summary>
        internal static string NormalizedFromPayload(byte[] normalizedPayload, string context)
        {
            if (normalizedPayload == null) throw new ArgumentNullException(nameof(normalizedPayload));
            if (context == null) throw new ArgumentNullException(nameof(context));
            return Sha256Core(Encoding.UTF8.GetBytes(NormalizedContextPrefix + context), normalizedPayload);
        }

        private static string Sha256Core(byte[] contextBytes, byte[] snapshotBytes)
        {
            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                Span<byte> length = stackalloc byte[8];
                WriteUInt64(length, (ulong)contextBytes.Length);
                hash.AppendData(length);
                hash.AppendData(contextBytes);
                WriteUInt64(length, (ulong)snapshotBytes.Length);
                hash.AppendData(length);
                hash.AppendData(snapshotBytes);
                return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }
        }

        private static void WriteUInt64(Span<byte> destination, ulong value)
        {
            for (int i = 0; i < 8; i++) destination[i] = (byte)(value >> (i * 8));
        }
    }
}
