using System;
using System.Linq.Expressions;
using System.Reflection;

namespace KingdomEnhancedMod;

internal static class MonoFastRead
{
    private static readonly Func<UnityEngine.Object, IntPtr> NativeCachedPtr
        = CompileCachedPtr<UnityEngine.Object>();

    internal static bool IsLive(UnityEngine.Object obj)
    {
        if (NativeCachedPtr != null)
            return !ReferenceEquals(obj, null) && NativeCachedPtr(obj) != IntPtr.Zero;
        return obj != null;
    }

    internal static IntPtr CachedPtr(UnityEngine.Object obj)
    {
        if (NativeCachedPtr != null)
            return ReferenceEquals(obj, null) ? IntPtr.Zero : NativeCachedPtr(obj);
        return !obj ? IntPtr.Zero : MonoObjectIdentity.Key(obj);
    }

    internal static Func<T, IntPtr> CompileCachedPtr<T>()
    {
        var field = typeof(T).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.FieldType != typeof(IntPtr)) return null;
        var obj = Expression.Parameter(typeof(T));
        return Expression.Lambda<Func<T, IntPtr>>(Expression.Field(obj, field), obj).Compile();
    }
}
