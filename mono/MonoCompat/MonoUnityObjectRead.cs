using System;

namespace KingdomEnhancedMod;

internal static class MonoFastRead
{
    internal static IntPtr CachedPtr(UnityEngine.Object obj)
        => !obj ? IntPtr.Zero : MonoObjectIdentity.Key(obj);
}
