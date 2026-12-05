// Standard compiler metadata for net6 only: Unity interop can export public namesakes without the required constructors.
// Keep nullable checking/annotations enabled; never edit the shared generated Unity assembly.
#if NET6_0
#nullable enable
namespace System.Runtime.CompilerServices
{
    internal sealed class NullableAttribute : System.Attribute
    {
        public readonly byte[] NullableFlags;
        public NullableAttribute(byte flag) { NullableFlags = new byte[] { flag }; }
        public NullableAttribute(byte[] flags) { NullableFlags = flags; }
    }

    internal sealed class NullableContextAttribute : System.Attribute
    {
        public readonly byte Flag;
        public NullableContextAttribute(byte flag) { Flag = flag; }
    }
}
#endif
