using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace KingdomEnhancedMod;

internal static class MonoObjectIdentity
{
    private sealed class IdBox
    {
        internal readonly IntPtr Value;

        internal IdBox(long value) => Value = new IntPtr(value);
    }

    // Unity instance IDs are signed 32-bit values.
    private static long _lastId = (1L << 40) - 1;
    private static readonly ConditionalWeakTable<object, IdBox> ManagedIds = new();

#if !MONO_COMPAT_PURE_TEST
    internal static IntPtr Ptr(UnityEngine.Object obj)
        => ReferenceEquals(obj, null) ? IntPtr.Zero : (IntPtr)(long)obj.GetInstanceID();
#endif

    internal static IntPtr Ptr(object obj)
    {
        if (ReferenceEquals(obj, null)) return IntPtr.Zero;
#if !MONO_COMPAT_PURE_TEST
        if (obj is UnityEngine.Object unityObject) return Ptr(unityObject);
#endif
        if (obj.GetType().IsValueType) return IntPtr.Zero;
        return ManagedIds.GetValue(obj, static _ => new IdBox(Interlocked.Increment(ref _lastId))).Value;
    }

    internal static bool Same(object a, object b)
    {
        if (ReferenceEquals(a, b)) return true;
        IntPtr first = Ptr(a);
        return first != IntPtr.Zero && first == Ptr(b);
    }
}
