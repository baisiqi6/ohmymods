using System;

namespace Il2CppInterop.Runtime.Injection
{
    internal sealed class RegisterTypeOptions
    {
        public Type[] Interfaces { get; set; }
    }

    internal static class ClassInjector
    {
        internal static bool IsTypeRegisteredInIl2Cpp<T>() => true;
        internal static bool IsTypeRegisteredInIl2Cpp(Type type) => true;
        internal static void RegisterTypeInIl2Cpp<T>() { }
        internal static void RegisterTypeInIl2Cpp(Type type) { }
        internal static void RegisterTypeInIl2Cpp(Type type, RegisterTypeOptions options) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class RegisterTypeInIl2CppAttribute : Attribute { }
}

namespace Il2CppInterop.Runtime.Attributes
{
    [AttributeUsage(AttributeTargets.All)]
    internal sealed class HideFromIl2CppAttribute : Attribute { }
}

namespace Il2CppInterop.Runtime
{
    internal static class DelegateSupport
    {
        internal static T ConvertDelegate<T>(Delegate d)
            => d is T typed ? typed : (T)(object)Delegate.CreateDelegate(typeof(T), d.Target, d.Method);
    }

    internal static class Il2CppType
    {
        internal static Type Of<T>() => typeof(T);
    }

    internal class ObjectCollectedException : Exception { }
}

namespace Il2CppInterop.Runtime.Runtime { }

namespace KingdomEnhancedMod
{
    internal static class MonoCastExtensions
    {
        internal static T TryCast<T>(this object obj) where T : class => obj as T;
        internal static T Cast<T>(this object obj) where T : class => (T)obj;
        internal static T Unbox<T>(this object obj) where T : struct => (T)obj;
    }
}
