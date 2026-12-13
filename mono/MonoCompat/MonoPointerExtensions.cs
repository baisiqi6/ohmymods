using System;

namespace KingdomEnhancedMod;

internal static class MonoPointerExtensions
{
    extension<T>(T obj) where T : class
    {
        public IntPtr Pointer => MonoObjectIdentity.Key(obj);
    }

    extension(UnityEngine.Object obj)
    {
        public IntPtr m_CachedPtr => MonoFastRead.CachedPtr(obj);
    }
}
