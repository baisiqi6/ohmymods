using System.Reflection;

namespace Il2CppInterop.Runtime.InteropTypes.Arrays;

// Add an in-place span to the existing indexer-only managed test double.
// The two platform builds verify the actual interop API independently.
internal static class SpanStub<T>
{
    internal static readonly FieldInfo Items = typeof(Il2CppStructArray<T>).GetField("_items", BindingFlags.Instance | BindingFlags.NonPublic);
    internal static int Calls;
}

internal static class SpanStub
{
    internal static Span<T> AsSpan<T>(this Il2CppStructArray<T> array)
    {
        SpanStub<T>.Calls++;
        return (T[])SpanStub<T>.Items.GetValue(array);
    }
}
