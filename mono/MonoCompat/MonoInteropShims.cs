using System;

namespace Il2CppInterop.Runtime.Injection
{
    internal static class ClassInjector
    {
        internal static bool IsTypeRegisteredInIl2Cpp<T>() => true;
        internal static bool IsTypeRegisteredInIl2Cpp(Type type) => true;
        internal static void RegisterTypeInIl2Cpp<T>() { }
        internal static void RegisterTypeInIl2Cpp(Type type) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class RegisterTypeInIl2CppAttribute : Attribute { }
}

namespace Il2CppInterop.Runtime.Attributes
{
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Constructor | AttributeTargets.Property)]
    internal sealed class HideFromIl2CppAttribute : Attribute { }
}

namespace Il2CppInterop.Runtime
{
    internal static class Il2CppType
    {
        internal static Type Of<T>() => typeof(T);
    }

    internal class ObjectCollectedException : Exception { }
}

namespace KingdomEnhancedMod
{
    internal static class MonoCastExtensions
    {
        internal static T TryCast<T>(this object obj) where T : class => obj as T;
        internal static T Cast<T>(this object obj) where T : class => (T)obj;
    }
}
