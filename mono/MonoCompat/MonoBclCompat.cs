using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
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
            var hash = new byte[32];
            HashSha256(data, hash);
            return hash;
        }

        internal static void HashSha256(ReadOnlySpan<byte> data, Span<byte> destination)
        {
            using var sha = SHA256.Create();
            if (!sha.TryComputeHash(data, destination, out int written) || written != 32)
                throw new CryptographicException("Invalid SHA-256 digest length.");
        }

        internal static string ToHexString(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "");

#if MONO
        internal static string TrimEndingDirectorySeparator(string path)
            => path.Length > Path.GetPathRoot(path).Length && path[path.Length - 1] == Path.DirectorySeparatorChar
                ? path.Substring(0, path.Length - 1)
                : path;

        internal static bool IsSymbolicLink(FileSystemInfo entry)
        {
            // One byte is enough to detect a link, including a dangling link.
            if (ReadLink(entry.FullName, out _, (UIntPtr)1).ToInt64() >= 0) return true;
            int error = Marshal.GetLastWin32Error();
            if (error == 22 || error == 2) return false; // EINVAL (regular entry) or ENOENT.
            throw new IOException($"readlink failed for '{entry.FullName}' (errno {error}).");
        }

        internal static void MoveOverwriting(string source, string destination)
        {
            // Both Palace callers place their temporary file beside the destination.
            if (Rename(source, destination) != 0)
                throw new IOException($"rename failed for '{destination}' (errno {Marshal.GetLastWin32Error()}).");
        }

        [DllImport("libSystem.B.dylib", EntryPoint = "readlink", SetLastError = true)]
        private static extern IntPtr ReadLink(string path, out byte buffer, UIntPtr size);

        [DllImport("libSystem.B.dylib", EntryPoint = "rename", SetLastError = true)]
        private static extern int Rename(string source, string destination);
#endif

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
