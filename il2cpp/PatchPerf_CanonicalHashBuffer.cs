using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KingdomEnhancedMod;

// Pure copy elimination for the three canonical island fingerprints:
//   HeroRecruitmentFingerprint.Hash       (hero-island-objects-v2)
//   MusketeerArchive.IslandHash           (musketeer-island-objects-v2)
//   HeavyShieldSnapshotFingerprint.Hash   (heavy-shield-island-objects-v3)
//
// Each of them serializes the canonical island object into a local default MemoryStream,
// disposes the Utf8JsonWriter (complete buffer committed), then appends the whole thing to
// an IncrementalHash. `stream.ToArray()` clones the entire buffer first — one full canonical
// JSON per hash in LOH/Gen2 traffic; `GetBuffer()` exposes the same committed bytes without
// a copy. Both IncrementalHash.AppendData overloads consume identical byte sequences, so the
// digest is unchanged (proved by the source-linked tests in puretests/).
//
// Preconditions, exactly the three call sites as written:
//   * stream is `new MemoryStream()` (default constructor -> GetBuffer() is usable and
//     origin is 0; a non-exposable MemoryStream throws UnauthorizedAccessException —
//     fail-closed, and all three call sites are default-constructor streams. If a future
//     call site cannot expose its buffer, keep the old ToArray() copy there),
//   * the writer has been disposed so the buffer holds the complete canonical JSON,
//   * only the committed range is read: buffer[0 .. Length], never capacity (a reused or
//     pre-sized stream leaves stale bytes past Length),
//   * the span is consumed synchronously by the crypto call and never escapes.
// `checked` is pure defence: MemoryStream.Length is already an int, so it cannot overflow
// today; it keeps the helper honest if the stream type ever changes.
internal static class CanonicalHashBuffer
{
    internal static void AppendTo(IncrementalHash hash, MemoryStream stream)
    {
        hash.AppendData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
    }
}

internal static class IslandSaveJsonScope
{
    [ThreadStatic] private static Scope _current;

    internal sealed class Scope
    {
        internal Scope Previous;
        internal IntPtr IslandPtr;
        internal string RawJson;
        internal byte[] CanonicalBuffer;
        internal int CanonicalLength;
        internal bool HasCanonical;
        internal bool Disposed;
    }

    internal static Scope Enter()
    {
        _current = new Scope { Previous = _current };
        return _current;
    }

    internal static void Exit(Scope scope)
    {
        if (scope == null || scope.Disposed) return;
        scope.Disposed = true;
        try
        {
            if (ReferenceEquals(_current, scope)) _current = scope.Previous;
            else
            {
                for (Scope child = _current; child != null; child = child.Previous)
                {
                    if (!ReferenceEquals(child.Previous, scope)) continue;
                    child.Previous = scope.Previous;
                    break;
                }
            }
            scope.Previous = null;
            scope.RawJson = null;
            scope.IslandPtr = IntPtr.Zero;
        }
        finally { ReleaseCanonical(scope); }
    }

    internal static string GetOrSerialize(IntPtr islandPtr, Func<string> serializer)
    {
        Scope scope = _current;
        if (scope == null || islandPtr == IntPtr.Zero) return serializer();
        if (scope.IslandPtr == islandPtr && !string.IsNullOrEmpty(scope.RawJson)) return scope.RawJson;

        string json = serializer();
        if (!string.IsNullOrEmpty(json) && !scope.Disposed)
        {
            if (scope.IslandPtr != islandPtr) ReleaseCanonical(scope);
            scope.IslandPtr = islandPtr;
            scope.RawJson = json;
        }
        return json;
    }

    internal static bool Matches(string rawJson)
        => _current != null && rawJson != null && ReferenceEquals(_current.RawJson, rawJson);

    internal static bool TryGetCanonical(string rawJson, out ReadOnlySpan<byte> canonical)
    {
        if (Matches(rawJson) && _current.HasCanonical)
        {
            canonical = _current.CanonicalBuffer.AsSpan(0, _current.CanonicalLength);
            return true;
        }
        canonical = default;
        return false;
    }

    internal static bool TryStoreCanonical(string rawJson, byte[] rentedBuffer, int length)
    {
        if (!Matches(rawJson) || _current.HasCanonical) return false;
        _current.CanonicalBuffer = rentedBuffer;
        _current.CanonicalLength = length;
        _current.HasCanonical = true;
        return true;
    }

    private static void ReleaseCanonical(Scope scope)
    {
        byte[] buffer = scope.CanonicalBuffer;
        scope.CanonicalBuffer = null;
        scope.CanonicalLength = 0;
        scope.HasCanonical = false;
        if (buffer != null) ArrayPool<byte>.Shared.Return(buffer);
    }
}

internal static class CanonicalIslandJson
{
    internal const string KnightContextPrefix = "knight-normalized-v2\n";
    internal static readonly JsonReaderOptions ReaderOptions = new()
    {
        MaxDepth = 64, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow
    };

    // JsonDocument's string overload uses strict UTF-16 to UTF-8 transcoding.
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

    internal static string HashPrefixed(string json, ReadOnlySpan<byte> prefixUtf8)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(prefixUtf8);
        if (IslandSaveJsonScope.TryGetCanonical(json, out var canonical)) hash.AppendData(canonical);
        else if (IslandSaveJsonScope.Matches(json))
        {
            using var buffer = BuildCanonical(json);
            hash.AppendData(buffer.WrittenSpan);
            buffer.StoreInScope(json);
        }
        else HashJson(hash, json, -1, false, out _);
        return FinishHash(hash);
    }

    internal static string HashPrefixedUtf8(ReadOnlySpan<byte> utf8Json, ReadOnlySpan<byte> prefixUtf8,
        out bool projected, int projectLandValue = -1, bool strictPreimageLand = false)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(prefixUtf8);
        HashJson(hash, utf8Json, projectLandValue, strictPreimageLand, out projected);
        return projectLandValue >= 0 && !projected ? null : FinishHash(hash);
    }

    internal static string HashProjected(string json, ReadOnlySpan<byte> prefix, int land, bool strict)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(prefix);
        HashJson(hash, json, land, strict, out bool projected);
        return projected ? FinishHash(hash) : null;
    }

    internal static string HashKnightNormalized(string rawSnapshot, string context)
    {
        byte[] contextBytes = Encoding.UTF8.GetBytes(KnightContextPrefix + context);
        if (IslandSaveJsonScope.TryGetCanonical(rawSnapshot, out var canonical))
            return HashLengthPrefixed(contextBytes, canonical);
        using var buffer = BuildCanonical(rawSnapshot);
        string result = HashLengthPrefixed(contextBytes, buffer.WrittenSpan);
        buffer.StoreInScope(rawSnapshot);
        return result;
    }

    internal static byte[] BuildNormalizedPayloadArray(string rawSnapshot)
    {
        if (IslandSaveJsonScope.TryGetCanonical(rawSnapshot, out var canonical)) return canonical.ToArray();
        using var buffer = BuildCanonical(rawSnapshot);
        byte[] result = buffer.WrittenSpan.ToArray();
        buffer.StoreInScope(rawSnapshot);
        return result;
    }

    internal static string HashLengthPrefixed(ReadOnlySpan<byte> context, ReadOnlySpan<byte> canonical)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> length = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(length, (ulong)context.Length);
        hash.AppendData(length);
        hash.AppendData(context);
        BinaryPrimitives.WriteUInt64LittleEndian(length, (ulong)canonical.Length);
        hash.AppendData(length);
        hash.AppendData(canonical);
        return FinishHash(hash);
    }

    internal static string HashHeavyShield(string guid, int challenge, int land, string rawIslandJson, bool projectLandZero)
    {
        if (guid == null || !Guid.TryParseExact(guid, "D", out var parsed) || guid != parsed.ToString("D"))
            throw new FormatException("guid");
        if (challenge < 0) throw new FormatException("challenge");
        if (land < 0) throw new FormatException("land");
        if (string.IsNullOrEmpty(rawIslandJson)) throw new FormatException("island");
        byte[] prefix = Encoding.UTF8.GetBytes("heavy-shield-island-objects-v3\n" + guid + "\n"
            + challenge.ToString(CultureInfo.InvariantCulture) + "\n" + land.ToString(CultureInfo.InvariantCulture) + "\n");
        try
        {
            return projectLandZero ? HashProjected(rawIslandJson, prefix, land, false) : HashPrefixed(rawIslandJson, prefix);
        }
        catch (JsonException) { throw new FormatException("island json"); }
    }

    private static string FinishHash(IncrementalHash hash)
    {
#if NETSTANDARD2_1
        return BitConverter.ToString(hash.GetHashAndReset()).Replace("-", "").ToLowerInvariant();
#else
        Span<byte> digest = stackalloc byte[32];
        hash.GetHashAndReset(digest);
        return Convert.ToHexString(digest).ToLowerInvariant();
#endif
    }

    private static void HashJson(IncrementalHash hash, string json, int land, bool strict, out bool projected)
    {
        byte[] utf8 = RentUtf8(json);
        try { HashJson(hash, utf8.AsSpan(0, StrictUtf8.GetBytes(json.AsSpan(), utf8)), land, strict, out projected); }
        finally { ArrayPool<byte>.Shared.Return(utf8); }
    }

    private static void HashJson(IncrementalHash hash, ReadOnlySpan<byte> utf8, int land, bool strict, out bool projected)
    {
        using var buffer = new IncrementalHashBufferWriter(hash);
        WriteCanonical(utf8, buffer, land, strict, out projected);
        buffer.Flush();
    }

    private static PooledArrayBufferWriter BuildCanonical(string json)
    {
        byte[] utf8 = RentUtf8(json);
        PooledArrayBufferWriter buffer = null;
        try
        {
            int length = StrictUtf8.GetBytes(json.AsSpan(), utf8);
            buffer = new PooledArrayBufferWriter(length);
            WriteCanonical(utf8.AsSpan(0, length), buffer, -1, false, out _);
            return buffer;
        }
        catch { buffer?.Dispose(); throw; }
        finally { ArrayPool<byte>.Shared.Return(utf8); }
    }

    internal static void ValidateUtf8(ReadOnlySpan<byte> utf8) => StrictUtf8.GetCharCount(utf8);

    private static byte[] RentUtf8(string json)
    {
        try { return ArrayPool<byte>.Shared.Rent(StrictUtf8.GetByteCount(json)); }
        catch (EncoderFallbackException)
        {
            throw new ArgumentException("Cannot transcode invalid UTF-16 string to UTF-8 JSON text.");
        }
    }

    internal static void ValidateSyntax(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(json, ReaderOptions);
        if (!reader.Read()) throw new JsonException("empty json");
        reader.Skip();
        if (reader.Read()) throw new JsonException("trailing json");
    }

    private static void WriteCanonical(ReadOnlySpan<byte> utf8, IBufferWriter<byte> output,
        int projectLand, bool strictLand, out bool projected)
    {
        // The DOM validated the complete input before any semantic checks. Recheck syntax on
        // semantic failures to preserve that precedence without a second pass on valid saves.
        try { WriteObject(utf8, output, projectLand, strictLand, out projected); }
        catch (Exception e) when (e is FormatException or InvalidOperationException or ArgumentException)
        {
            ValidateSyntax(utf8);
            throw;
        }
    }

    private static void WriteObject(ReadOnlySpan<byte> utf8, IBufferWriter<byte> output,
        int projectLand, bool strictLand, out bool projected)
    {
        projected = false;
        var reader = new Utf8JsonReader(utf8, ReaderOptions);
        if (!reader.Read()) throw new JsonException("island json");
        if (reader.TokenType != JsonTokenType.StartObject) throw new FormatException("island object required");
        using var writer = new Utf8JsonWriter(output);
        var names = new HashSet<string>(StringComparer.Ordinal);
        writer.WriteStartObject();
        bool land = false;
        while (reader.Read() && reader.CurrentDepth != 0)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    if (reader.CurrentDepth == 1)
                    {
                        string name = reader.GetString();
                        if (!names.Add(name)) throw new FormatException("duplicate island property");
                        if (name is "playTimeDays" or "lastPlayedTimeDays" or "_islandTimePlayed")
                        {
                            reader.Skip();
                            break;
                        }
                        land = projectLand >= 0 && name == "land";
                        writer.WritePropertyName(name);
                    }
                    else WriteText(ref reader, writer, true);
                    break;
                case JsonTokenType.String: WriteText(ref reader, writer, false); break;
                case JsonTokenType.Number:
                    if (land && reader.TryGetInt32(out int value) && value == projectLand
                        && (!strictLand || IsUnsignedInteger(reader.ValueSpan)))
                    {
                        writer.WriteNumberValue(0);
                        projected = true;
                    }
                    else writer.WriteRawValue(reader.ValueSpan, skipInputValidation: true);
                    break;
                case JsonTokenType.StartObject: writer.WriteStartObject(); break;
                case JsonTokenType.EndObject: writer.WriteEndObject(); break;
                case JsonTokenType.StartArray: writer.WriteStartArray(); break;
                case JsonTokenType.EndArray: writer.WriteEndArray(); break;
                case JsonTokenType.True: writer.WriteBooleanValue(true); break;
                case JsonTokenType.False: writer.WriteBooleanValue(false); break;
                case JsonTokenType.Null: writer.WriteNullValue(); break;
            }
            // Projection applies to the immediate value of the top-level property only.
            if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1) land = false;
        }
        if (reader.TokenType != JsonTokenType.EndObject) throw new JsonException("island json");
        if (reader.Read()) throw new JsonException("trailing json");
        writer.WriteEndObject();
    }

    private static bool IsUnsignedInteger(ReadOnlySpan<byte> value)
    {
        if (value.Length > 1 && value[0] == (byte)'0') return false;
        foreach (byte digit in value)
            if (digit < (byte)'0' || digit > (byte)'9') return false;
        return true;
    }

    private static void WriteText(ref Utf8JsonReader reader, Utf8JsonWriter writer, bool property)
    {
        ReadOnlySpan<byte> text = reader.ValueSpan;
        int slash = text.IndexOf((byte)'\\');
        if (slash < 0)
        {
            WriteUtf8Text(writer, text, property);
            return;
        }
        for (int i = slash; i < text.Length; i++)
        {
            if (text[i] != (byte)'\\') continue;
            if (text[++i] != (byte)'u') continue;
            string decoded = reader.GetString();
            if (property) writer.WritePropertyName(decoded);
            else writer.WriteStringValue(decoded);
            return;
        }
        byte[] rented = null;
        Span<byte> unescaped = text.Length <= 512 ? stackalloc byte[text.Length]
            : (rented = ArrayPool<byte>.Shared.Rent(text.Length));
        try
        {
            text.Slice(0, slash).CopyTo(unescaped);
            int written = slash;
            for (int i = slash; i < text.Length; i++)
            {
                byte value = text[i];
                if (value == (byte)'\\')
                    value = text[++i] switch
                    {
                        (byte)'b' => (byte)'\b', (byte)'f' => (byte)'\f', (byte)'n' => (byte)'\n',
                        (byte)'r' => (byte)'\r', (byte)'t' => (byte)'\t', var escaped => escaped
                    };
                unescaped[written++] = value;
            }
            WriteUtf8Text(writer, unescaped.Slice(0, written), property);
        }
        finally { if (rented != null) ArrayPool<byte>.Shared.Return(rented); }
    }

    private static void WriteUtf8Text(Utf8JsonWriter writer, ReadOnlySpan<byte> text, bool property)
    {
        if (property) writer.WritePropertyName(text);
        else writer.WriteStringValue(text);
    }
}

// The JSON writer requests contiguous memory for each token. Flush between requests,
// keeping the usual working buffer at 64 KiB, with a larger rental only for a large token.
internal sealed class IncrementalHashBufferWriter : IBufferWriter<byte>, IDisposable
{
    private readonly IncrementalHash _hash;
    private byte[] _buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
    private int _written;

    internal IncrementalHashBufferWriter(IncrementalHash hash) { _hash = hash; }
    public void Advance(int count) => _written += count;
    public Memory<byte> GetMemory(int sizeHint = 0) { Ensure(sizeHint); return _buffer.AsMemory(_written); }
    public Span<byte> GetSpan(int sizeHint = 0) { Ensure(sizeHint); return _buffer.AsSpan(_written); }

    private void Ensure(int sizeHint)
    {
        sizeHint = Math.Max(1, sizeHint);
        if (sizeHint <= _buffer.Length - _written) return;
        Flush();
        if (sizeHint <= _buffer.Length) return;
        byte[] larger = ArrayPool<byte>.Shared.Rent(sizeHint);
        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = larger;
    }

    internal void Flush()
    {
        _hash.AppendData(_buffer.AsSpan(0, _written));
        _written = 0;
    }

    public void Dispose() => ArrayPool<byte>.Shared.Return(_buffer);
}

internal sealed class PooledArrayBufferWriter : IBufferWriter<byte>, IDisposable
{
    private byte[] _buffer;
    private int _written;

    internal PooledArrayBufferWriter(int capacity) { _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(256, capacity)); }
    internal ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _written);
    public void Advance(int count) => _written += count;
    public Memory<byte> GetMemory(int sizeHint = 0) { Ensure(sizeHint); return _buffer.AsMemory(_written); }
    public Span<byte> GetSpan(int sizeHint = 0) { Ensure(sizeHint); return _buffer.AsSpan(_written); }

    private void Ensure(int sizeHint)
    {
        sizeHint = Math.Max(1, sizeHint);
        if (sizeHint <= _buffer.Length - _written) return;
        byte[] larger = ArrayPool<byte>.Shared.Rent(Math.Max(checked(_written + sizeHint), checked(_buffer.Length * 2)));
        WrittenSpan.CopyTo(larger);
        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = larger;
    }

    internal void StoreInScope(string json)
    {
        if (IslandSaveJsonScope.TryStoreCanonical(json, _buffer, _written)) _buffer = null;
    }

    public void Dispose()
    {
        if (_buffer != null) ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = null;
    }
}
