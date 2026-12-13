using System;
using System.Buffers.Binary;

namespace PixelFxTests;

internal static class PngHeader
{
    internal static bool TryReadDimensions(byte[] bytes, out int width, out int height)
    {
        width = height = 0;
        if (bytes == null || bytes.Length < 33
            || !bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            || BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(8)) != 13
            || !bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8)) return false;
        width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));
        height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
        return width is > 0 and <= 4096 && height is > 0 and <= 4096;
    }
}
