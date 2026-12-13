using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace KingdomEnhancedMod;

// Paired backup of one accepted native save: a single JSON container that stores the exact
// native bytes together with the digests of both sides of the pairing:
//
//   {"version":1,"file":"...","nativeSha256":"...","archiveSha256":"...","native":"<base64>"}
//
// Exactly those five fields, all required, types exact, unknown/duplicate fields, trailing
// content, UTF-8 BOM and non-canonical base64 refused. The career identity is never accepted
// from the caller: Save re-extracts the document from the given native bytes, and TryRecover
// decodes the career archive from the actual current native payload. Recovery accepts only a
// current native whose whole bytes equal the stored native (SHA-256 and byte-for-byte equality)
// and whose embedded key parses; it never guesses by recency, mtime or record count, never
// restores a native save, never writes a sidecar and never creates a character.
//
// Save writes a temp file, flushes it to disk (Flush(true)), then replaces the primary under a
// process lock with a compare-and-swap recheck of the observed primary bytes; a change observed
// between probe and replace is refused. This protects cooperating calls in this process - it is
// not an atomic cross-process CAS, so paired-writer ownership must still be constrained by the
// caller. The previous complete V1 container rotates to .bak exactly on that replace. A failed
// save leaves primary and bak untouched, and an unrecognized primary (corrupt, unreadable,
// foreign file or future version) is never overwritten and never rotated into .bak. TryRecover
// shows the primary first and falls back to a valid bak only when the primary is missing or
// corrupt; a future primary is never downgraded.
internal static class MusketeerPairedBackup
{
    internal const int Version = 1;
    internal const int MaxPairBytes = 50 * 1024 * 1024;

    private static readonly object Gate = new();
    private static string LastSavedPath, LastSavedFile;
    private static byte[] LastSavedPairSha256;
    private static string LastSavedNativeSha256, LastSavedArchiveSha256;

    internal static void ResetCacheForTests()
    {
        lock (Gate)
        {
            LastSavedPath = LastSavedFile = LastSavedNativeSha256 = LastSavedArchiveSha256 = null;
            LastSavedPairSha256 = null;
        }
    }

    private enum ContainerStatus { Missing, Valid, Corrupt, Unsupported, Io }

    private sealed class Container
    {
        internal string File;
        internal string NativeSha256;
        internal string ArchiveSha256;
        internal byte[] Native;
    }

    internal static bool Save(string path, string file, byte[] native, out string reason)
    {
        if (!ValidateSaveInputs(path, file, native, out reason)) return false;
        // External callers must prove the pairing from the actual native bytes.
        if (!MusketeerNativeArchive.TryExtractDocument(native, file, out _, out _, out byte[] archiveBytes, out bool unsupported, out string extractReason))
        {
            reason = unsupported ? "unsupported:" + extractReason : extractReason;
            return false;
        }
        return SaveCore(path, file, native, archiveBytes, skipIdentical: false, out reason);
    }

    // The writer harvest supplies the archive already verified against these exact native bytes.
    internal static bool SaveVerified(string path, string file, byte[] native, byte[] verifiedArchiveBytes, out string reason)
    {
        if (!ValidateSaveInputs(path, file, native, out reason)) return false;
        if (verifiedArchiveBytes == null || verifiedArchiveBytes.Length == 0) { reason = "archive"; return false; }
        if (verifiedArchiveBytes.Length > MusketeerNativeArchive.MaxArchiveBytes) { reason = "archive-size"; return false; }
        return SaveCore(path, file, native, verifiedArchiveBytes, skipIdentical: true, out reason);
    }

    private static bool ValidateSaveInputs(string path, string file, byte[] native, out string reason)
    {
        reason = null;
        if (!MusketeerNativeArchive.ValidFile(file)) { reason = "file"; return false; }
        if (string.IsNullOrEmpty(path)) { reason = "path"; return false; }
        if (native == null || native.Length == 0) { reason = "native"; return false; }
        if (native.Length > MusketeerNativeArchive.MaxNativeCompressedBytes) { reason = "native-size"; return false; }
        return true;
    }

    private static bool SaveCore(string path, string file, byte[] native, byte[] archiveBytes, bool skipIdentical, out string reason)
    {
        reason = null;
        if (file.Length > MaxPairBytes - (native.Length + 2) / 3 * 4) { reason = "size"; return false; }
        string nativeSha = ShaHex(native), archiveSha = ShaHex(archiveBytes);
        using var built = BuildContainer(file, nativeSha, archiveSha, native);
        ReadOnlySpan<byte> bytes = built.WrittenSpan;
        if (bytes.Length > MaxPairBytes) { reason = "size"; return false; }

        lock (Gate)
        {
            ContainerStatus status = ReadBytes(path, out byte[] primaryBytes, out string probeReason);
            if (status != ContainerStatus.Missing && status != ContainerStatus.Valid) { reason = probeReason; return false; }
            if (status == ContainerStatus.Valid)
            {
                bool verified = MatchesLastSaved(path, file, primaryBytes);
                if (!verified)
                {
                    status = ParseContainer(primaryBytes, out Container primary, out probeReason);
                    if (status != ContainerStatus.Valid) { reason = probeReason; return false; }
                    if (!string.Equals(primary.File, file, StringComparison.Ordinal)) { reason = "pair-file"; return false; }
                }
                if (skipIdentical && (!verified || (LastSavedNativeSha256 == nativeSha && LastSavedArchiveSha256 == archiveSha))
                    && bytes.SequenceEqual(primaryBytes)) return true;
            }
            string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                WriteDurable(temporary, bytes);
                if (status == ContainerStatus.Missing)
                {
                    // CAS: a primary that appeared after the probe must not be replaced.
                    if (File.Exists(path) || Directory.Exists(path)) { reason = "external"; return false; }
                    File.Move(temporary, path);
                }
                else
                {
                    if (!File.Exists(path)) { reason = "external"; return false; }
                    byte[] current;
                    try { current = File.ReadAllBytes(path); }
                    catch (Exception e) { reason = "io:" + e.GetType().Name; return false; }
                    if (!BytesEqual(current, primaryBytes)) { reason = "external"; return false; }
                    File.Replace(temporary, path, path + ".bak", true);
                }
                temporary = null;
                if (!bytes.SequenceEqual(File.ReadAllBytes(path))) { reason = "readback"; return false; }
#if NETSTANDARD2_1
                LastSavedPairSha256 = MonoBclCompat.HashSha256(bytes);
#else
                LastSavedPairSha256 = SHA256.HashData(bytes);
#endif
                LastSavedPath = path;
                LastSavedFile = file;
                LastSavedNativeSha256 = nativeSha;
                LastSavedArchiveSha256 = archiveSha;
                return true;
            }
            catch (Exception e) { reason = "io:" + e.GetType().Name; return false; }
            finally { if (temporary != null) TryDelete(temporary); }
        }
    }

    internal static bool TryRecover(string path, string file, byte[] currentNative, out string raw, out MusketeerArchive archive, out string reason)
    {
        raw = null;
        archive = null;
        reason = null;
        if (!MusketeerNativeArchive.ValidFile(file)) { reason = "file"; return false; }
        if (string.IsNullOrEmpty(path)) { reason = "path"; return false; }
        if (currentNative == null || currentNative.Length == 0) { reason = "native"; return false; }
        if (currentNative.Length > MusketeerNativeArchive.MaxNativeCompressedBytes) { reason = "native-size"; return false; }

        if (!ReadPair(path, file, out Container container, out reason)) return false;
        if (!string.Equals(ShaHex(currentNative), container.NativeSha256, StringComparison.OrdinalIgnoreCase)
            || !BytesEqual(currentNative, container.Native))
        {
            reason = "mismatch";
            return false;
        }
        if (!MusketeerNativeArchive.TryExtractDocument(currentNative, file, out raw, out archive, out byte[] archiveBytes, out bool unsupported, out string extractReason))
        {
            raw = null;
            archive = null;
            reason = unsupported ? "unsupported:" + extractReason : extractReason;
            return false;
        }
        if (!string.Equals(ShaHex(archiveBytes), container.ArchiveSha256, StringComparison.OrdinalIgnoreCase))
        {
            raw = null;
            archive = null;
            reason = "archive-digest";
            return false;
        }
        return true;
    }

    // Primary first; bak is consulted only when the primary is missing or corrupt. A future
    // primary is refused outright (no downgrade), and a valid container for another file is
    // never adopted as this file's pairing.
    private static bool ReadPair(string path, string file, out Container container, out string reason)
    {
        container = null;
        reason = null;
        ContainerStatus primaryStatus = ReadOne(path, out Container primary, out _, out string primaryReason);
        if (primaryStatus == ContainerStatus.Valid && string.Equals(primary.File, file, StringComparison.Ordinal))
        {
            container = primary;
            return true;
        }
        if (primaryStatus == ContainerStatus.Valid) { reason = "pair-file"; return false; }
        // A future primary is never downgraded, and an unreadable path (directory, I/O failure)
        // keeps its visible reason - only a missing or corrupt primary opens the bak fallback.
        if (primaryStatus != ContainerStatus.Missing && primaryStatus != ContainerStatus.Corrupt)
        {
            reason = primaryReason;
            return false;
        }

        ContainerStatus backupStatus = ReadOne(path + ".bak", out Container backup, out _, out string backupReason);
        if (backupStatus == ContainerStatus.Valid)
        {
            if (!string.Equals(backup.File, file, StringComparison.Ordinal)) { reason = "pair-file"; return false; }
            container = backup;
            return true;
        }
        if (primaryStatus == ContainerStatus.Missing)
        {
            reason = backupStatus == ContainerStatus.Missing ? "pair-missing" : backupReason;
            return false;
        }
        reason = backupStatus == ContainerStatus.Unsupported ? backupReason : primaryReason;
        return false;
    }

    private static bool MatchesLastSaved(string path, string file, byte[] bytes)
        => LastSavedPairSha256 != null && path == LastSavedPath && file == LastSavedFile
#if NETSTANDARD2_1
           && LastSavedPairSha256.AsSpan().SequenceEqual(MonoBclCompat.HashSha256(bytes));
#else
           && LastSavedPairSha256.AsSpan().SequenceEqual(SHA256.HashData(bytes));
#endif

    private static ContainerStatus ReadOne(string path, out Container container, out byte[] fileBytes, out string reason)
    {
        container = null;
        ContainerStatus status = ReadBytes(path, out fileBytes, out reason);
        return status == ContainerStatus.Valid ? ParseContainer(fileBytes, out container, out reason) : status;
    }

    private static ContainerStatus ReadBytes(string path, out byte[] fileBytes, out string reason)
    {
        fileBytes = null;
        reason = null;
        byte[] bytes;
        try
        {
            // A directory is an access failure, not a missing pair: it must never read as
            // "missing" (which would silently unlock the bak fallback or the write path).
            if (Directory.Exists(path)) { reason = "pair-directory"; return ContainerStatus.Io; }
            // Open the file directly: File.Exists returns false for an unsearchable parent or a
            // permission failure, which would silently turn a real access error into "missing".
            // Only a genuine FileNotFound/DirectoryNotFound is a missing pair; every other
            // failure stays an observable Io. The bounded read runs on this same opened handle,
            // so the observed length and the actual byte count cannot disagree silently - a
            // concurrent truncation or growth is refused instead of accepted.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            long length = stream.Length;
            if (length < 2) { reason = "pair-corrupt"; return ContainerStatus.Corrupt; }
            if (length > MaxPairBytes) { reason = "pair-size"; return ContainerStatus.Corrupt; }
            bytes = new byte[(int)length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int read = stream.Read(bytes, offset, bytes.Length - offset);
                if (read <= 0) { reason = "pair-corrupt"; return ContainerStatus.Corrupt; }
                offset += read;
            }
            if (stream.ReadByte() != -1) { reason = "pair-corrupt"; return ContainerStatus.Corrupt; }
        }
        catch (FileNotFoundException) { return ContainerStatus.Missing; }
        catch (DirectoryNotFoundException) { return ContainerStatus.Missing; }
        catch (Exception e) { reason = "io:" + e.GetType().Name; return ContainerStatus.Io; }
        fileBytes = bytes;
        return ContainerStatus.Valid;
    }

    private static ContainerStatus ParseContainer(byte[] bytes, out Container container, out string reason)
    {
        container = null;
        reason = null;
        if (MusketeerNativeArchive.HasBom(bytes)) { reason = "pair-bom"; return ContainerStatus.Corrupt; }
        int version = -1, versionCount = 0;
        bool objectRoot, v1Shape = true;
        MusketeerNativeArchive.JsonSlice fileNode = default, nativeShaNode = default, archiveShaNode = default, nativeNode = default;
        try
        {
            var reader = new Utf8JsonReader(bytes, CanonicalIslandJson.ReaderOptions);
            if (!reader.Read()) throw new JsonException("empty json");
            objectRoot = reader.TokenType == JsonTokenType.StartObject;
            if (!objectRoot) reader.Skip();
            else
            {
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    string name = reader.GetString();
                    reader.Read();
                    if (name == "version")
                    {
                        versionCount++;
                        if (versionCount == 1 && reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int value))
                            version = value;
                        reader.Skip();
                        continue;
                    }
                    if (reader.TokenType != JsonTokenType.String) { v1Shape = false; reader.Skip(); continue; }
                    var node = new MusketeerNativeArchive.JsonSlice(ref reader);
                    switch (name)
                    {
                        case "file" when fileNode.Length == 0: fileNode = node; break;
                        case "nativeSha256" when nativeShaNode.Length == 0: nativeShaNode = node; break;
                        case "archiveSha256" when archiveShaNode.Length == 0: archiveShaNode = node; break;
                        case "native" when nativeNode.Length == 0: nativeNode = node; break;
                        default: v1Shape = false; break;
                    }
                }
            }
            if (reader.Read()) throw new JsonException("trailing json");
        }
        catch (JsonException) { reason = "pair-json"; return ContainerStatus.Corrupt; }
        catch (InvalidOperationException)
        {
            try { CanonicalIslandJson.ValidateSyntax(bytes); }
            catch (JsonException) { reason = "pair-json"; return ContainerStatus.Corrupt; }
            throw;
        }

        // The version decides the schema before any V1 field or digest errors.
        if (!objectRoot || versionCount != 1 || version < 0) { reason = "pair-document"; return ContainerStatus.Corrupt; }
        if (version > Version) { reason = "pair-version"; return ContainerStatus.Unsupported; }
        if (version < Version) { reason = "pair-version"; return ContainerStatus.Corrupt; }
        if (!v1Shape || fileNode.Length == 0 || nativeShaNode.Length == 0 || archiveShaNode.Length == 0 || nativeNode.Length == 0)
        {
            reason = "pair-document";
            return ContainerStatus.Corrupt;
        }

        string file = ReadString(fileNode.Read(bytes));
        string nativeSha = ReadString(nativeShaNode.Read(bytes));
        string archiveSha = ReadString(archiveShaNode.Read(bytes));
        if (!MusketeerNativeArchive.IsSha256Hex(nativeSha) || !MusketeerNativeArchive.IsSha256Hex(archiveSha))
        {
            reason = "pair-digest";
            return ContainerStatus.Corrupt;
        }
        if (!TryReadNative(nativeNode.Read(bytes), out byte[] nativeBytes, out reason)) return ContainerStatus.Corrupt;
        if (!string.Equals(ShaHex(nativeBytes), nativeSha, StringComparison.OrdinalIgnoreCase))
        {
            reason = "pair-digest";
            return ContainerStatus.Corrupt;
        }
        // A V1 container is complete only when its stored native really carries the document
        // and the extracted archive matches archiveSha256. An embedded future document or
        // archive classifies as unsupported (never replaced, never downgraded to a bak);
        // every other extraction failure means the container is not intact.
        if (!MusketeerNativeArchive.TryExtractDocument(nativeBytes, file, out _, out _, out byte[] embeddedArchive, out bool embeddedUnsupported, out string embeddedReason))
        {
            if (embeddedUnsupported) { reason = embeddedReason; return ContainerStatus.Unsupported; }
            reason = embeddedReason;
            return ContainerStatus.Corrupt;
        }
        if (!string.Equals(ShaHex(embeddedArchive), archiveSha, StringComparison.OrdinalIgnoreCase))
        {
            reason = "archive-digest";
            return ContainerStatus.Corrupt;
        }
        container = new Container { File = file, NativeSha256 = nativeSha, ArchiveSha256 = archiveSha, Native = nativeBytes };
        return ContainerStatus.Valid;
    }

    private static string ReadString(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json);
        reader.Read();
        return reader.GetString();
    }

    private static bool TryReadNative(ReadOnlySpan<byte> json, out byte[] native, out string reason)
    {
        var reader = new Utf8JsonReader(json);
        reader.Read();
        ReadOnlySpan<byte> text = reader.ValueSpan;
        const int MaxNative = MusketeerNativeArchive.MaxNativeCompressedBytes;
        // Older V1 writers escaped '+' with the default JSON encoder. Apply the same
        // canonical base64 check after unescaping their strings.
        if (text.IndexOf((byte)'\\') >= 0)
        {
            bool decoded = MusketeerNativeArchive.TryDecodeBase64(reader.GetString(), MaxNative, out native, out reason);
            if (!decoded) reason = reason == "size" ? "pair-size" : "pair-native";
            return decoded;
        }

        native = null;
        reason = "pair-native";
        if (text.Length > 4 * ((long)MaxNative + 2) / 3) { reason = "pair-size"; return false; }
        if (text.Length == 0 || (text.Length & 3) != 0) return false;
        int padding = text[^1] != (byte)'=' ? 0 : text[^2] == (byte)'=' ? 2 : 1;
        if (padding != 0)
        {
            int sextet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"
                .IndexOf((char)text[^(padding + 1)]);
            if (sextet < 0 || (sextet & (padding == 2 ? 15 : 3)) != 0) return false;
        }
        // Exact length also rejects whitespace on runtimes whose base64 decoder tolerates it.
        if (!reader.TryGetBytesFromBase64(out byte[] decodedBytes) || decodedBytes.Length != text.Length / 4 * 3 - padding)
            return false;
        if (decodedBytes.Length > MaxNative) { reason = "pair-size"; return false; }
        native = decodedBytes;
        reason = null;
        return true;
    }

    private static PooledArrayBufferWriter BuildContainer(string file, string nativeSha, string archiveSha, byte[] native)
    {
        int capacity = Math.Min(MaxPairBytes, (native.Length + 2) / 3 * 4 + 256 + file.Length * 6);
        var buffer = new PooledArrayBufferWriter(capacity);
        try
        {
            using var writer = new Utf8JsonWriter(buffer);
            writer.WriteStartObject();
            writer.WriteNumber("version", Version);
            writer.WriteString("file", file);
            writer.WriteString("nativeSha256", nativeSha);
            writer.WriteString("archiveSha256", archiveSha);
            writer.WriteBase64String("native", native);
            writer.WriteEndObject();
            return buffer;
        }
        catch { buffer.Dispose(); throw; }
    }

    private static void WriteDurable(string path, ReadOnlySpan<byte> bytes)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(true);
    }

#if NETSTANDARD2_1
    private static string ShaHex(byte[] bytes) => MonoBclCompat.ToHexString(MonoBclCompat.HashSha256(bytes)).ToLowerInvariant();
#else
    private static string ShaHex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
#endif

    private static bool BytesEqual(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }
}
