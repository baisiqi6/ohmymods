using System;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace KingdomEnhancedMod
{
    internal static class MonoBclCompat
    {
        internal static string ComputeSha256Hex(byte[] data)
            => ToHexString(HashSha256(data));

        internal static byte[] HashSha256(ReadOnlySpan<byte> data)
        {
            using var sha = SHA256.Create();
            var hash = new byte[32];
            if (!sha.TryComputeHash(data, hash, out int written) || written != hash.Length)
                throw new CryptographicException("Invalid SHA-256 digest length.");
            return hash;
        }

        internal static string ToHexString(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "");

        internal static float Log2(float value) => (float)Math.Log(value, 2);

        internal static float BitIncrement(float value)
        {
            if (float.IsNaN(value) || value == float.PositiveInfinity) return value;
            if (value == 0f) return float.Epsilon;
            int bits = BitConverter.SingleToInt32Bits(value);
            return BitConverter.Int32BitsToSingle(bits + (value > 0f ? 1 : -1));
        }

        internal static float BitDecrement(float value) => -BitIncrement(-value);

        internal static int GetCurrentProcessId()
        {
            using var process = Process.GetCurrentProcess();
            return process.Id;
        }
    }
}

#if MONO
namespace KingdomEnhancedMod
{
    internal static class MonoInvariantFormatting
    {
        internal static string Create(IFormatProvider formatProvider, FormattableString value)
            => value.ToString(formatProvider);

        internal static StringBuilder Append(this StringBuilder builder, IFormatProvider formatProvider, FormattableString value)
            => builder.Append(value.ToString(formatProvider));
    }
}
#endif

#if NETSTANDARD2_1
namespace System.Runtime.CompilerServices
{
    // Required by the shared LocalSaveRedirectPolicy record.
    internal static class IsExternalInit { }
}
#endif
