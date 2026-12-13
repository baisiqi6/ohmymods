using System;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace KingdomEnhancedMod
{
    internal static class MonoBclCompat
    {
        internal static string ComputeSha256Hex(byte[] data)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }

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
