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

    // Zero-extended Unity instance IDs occupy only the low 32 bits.
    private const long ManagedIdTag = 0x4000_0000_0000_0000L;
    private static long _lastId;
    private static readonly ConditionalWeakTable<object, IdBox> ManagedIds = new();
    [ThreadStatic] private static (object Object, IntPtr Key) _recent;
    [ThreadStatic] private static (object Object, IntPtr Key) _previous;

    internal static IntPtr Key(object obj)
    {
        if (object.ReferenceEquals(obj, null)) return IntPtr.Zero;
        if (obj is Il2CppInterop.Runtime.InteropTypes.Arrays.IMonoArrayView array) obj = array.BackingArray;
        if (ReferenceEquals(obj, _recent.Object)) return _recent.Key;
        if (ReferenceEquals(obj, _previous.Object))
        {
            (_recent, _previous) = (_previous, _recent);
            return _recent.Key;
        }
        if (!ManagedIds.TryGetValue(obj, out var existing))
            existing = ManagedIds.GetValue(obj, CreateKey);
        _previous = _recent;
        _recent = (obj, existing.Value);
        return existing.Value;
    }

    private static IdBox CreateKey(object target)
    {
        if (target is UnityEngine.Object unityObject)
        {
            int id = unityObject.GetInstanceID();
            if (id != 0) return new IdBox((uint)id);
        }
        return new IdBox(ManagedIdTag | Interlocked.Increment(ref _lastId));
    }

    internal static bool TryKey(object obj, out IntPtr key)
    {
        key = Key(obj);
        return key != IntPtr.Zero;
    }

    internal static IntPtr Ptr(UnityEngine.Object obj) => Key(obj);
    internal static IntPtr Ptr(object obj) => obj != null && obj.GetType().IsValueType ? IntPtr.Zero : Key(obj);

    internal static bool Same(object a, object b)
    {
        if (ReferenceEquals(a, b)) return true;
        IntPtr first = Ptr(a);
        return first != IntPtr.Zero && first == Ptr(b);
    }
}
