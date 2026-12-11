#if IL2CPP && (BIE || ANDROID)
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
#if ANDROID
using MelonLoader.NativeUtils;
#else
using BepInEx.Unity.IL2CPP.Hook;
#endif
using HarmonyLib;
using Il2CppInterop.Common;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Runtime;

namespace KingdomEnhancedMod;

internal static unsafe class NativeDetourHelper
{
    internal sealed record Target(Type Type, string Name, Type ReturnType, params Type[] Parameters)
    {
        internal IntPtr Address, MethodInfo;
        internal bool Seen;
    }

    private static readonly HashSet<IntPtr> InstalledTargets = new();
#if ANDROID
    private static readonly List<(object Detour, Delegate Callback)> Roots = new();
    private static volatile bool _androidCallbacksEnabled;

    // LemonLoader removes Harmony owners on deinitialization, but these hooks stay attached.
    internal static bool AndroidCallbacksEnabled
    {
        get => _androidCallbacksEnabled;
        set => _androidCallbacksEnabled = value;
    }
#else
    private static readonly List<(INativeDetour Detour, Delegate Callback)> Roots = new();
#endif

    // Check declared IL2CPP method slots once before any of the hooks changes live code.
    internal static void ResolveTargets(params Target[] targets)
    {
        var byAddress = new Dictionary<IntPtr, Target>(targets.Length);
        foreach (Target target in targets)
        {
            try
            {
                target.Seen = false;
                target.Address = ResolveAddress(target);
                if (byAddress.TryAdd(target.Address, target)) continue;

                Target first = byAddress[target.Address];
                var error = new InvalidOperationException("Shares a native address with another hook target.");
                if (first.Address != IntPtr.Zero) Warn(first, error);
                first.Address = IntPtr.Zero;
                target.Address = IntPtr.Zero;
                Warn(target, error);
            }
            catch (Exception error) { Warn(target, error); }
        }
        if (byAddress.Count == 0) return;

        try { CheckDeclaredMethods(byAddress); }
        catch (Exception error)
        {
            foreach (Target target in targets)
            {
                if (target.Address == IntPtr.Zero) continue;
                target.Address = IntPtr.Zero;
                Warn(target, error);
            }
            return;
        }

        foreach (Target target in targets)
        {
            if (target.Address == IntPtr.Zero || target.Seen) continue;
            target.Address = IntPtr.Zero;
            Warn(target, new InvalidOperationException("Native MethodInfo was absent from the declared method slots."));
        }
    }

    private static void CheckDeclaredMethods(Dictionary<IntPtr, Target> byAddress)
    {
        IntPtr domain = IL2CPP.il2cpp_domain_get();
        if (domain == IntPtr.Zero) throw new InvalidOperationException("IL2CPP domain is unavailable.");

        // The native export writes size_t. Reserve a full native word for the interop ref uint.
        nuint assemblyCount = 0;
        IntPtr* assemblies = IL2CPP.il2cpp_domain_get_assemblies(domain, ref *(uint*)&assemblyCount);
        if (assemblies == null || assemblyCount == 0)
            throw new InvalidOperationException("IL2CPP assemblies are unavailable.");

        for (nuint i = 0; i < assemblyCount; i++)
        {
            IntPtr image = IL2CPP.il2cpp_assembly_get_image(assemblies[i]);
            if (image == IntPtr.Zero) throw new InvalidOperationException("Could not enumerate an IL2CPP image.");
            uint classCount = IL2CPP.il2cpp_image_get_class_count(image);
            for (uint j = 0; j < classCount; j++)
            {
                IntPtr klass = IL2CPP.il2cpp_image_get_class(image, j);
                if (klass == IntPtr.Zero) throw new InvalidOperationException("Could not enumerate an IL2CPP class.");
                IntPtr iterator = IntPtr.Zero, method;
                while ((method = IL2CPP.il2cpp_class_get_methods(klass, ref iterator)) != IntPtr.Zero)
                {
                    if (!byAddress.TryGetValue(*(IntPtr*)method, out Target target)
                        || target.Address == IntPtr.Zero) continue;
                    if (method == target.MethodInfo)
                    {
                        target.Seen = true;
                        continue;
                    }
                    target.Address = IntPtr.Zero;
                    Warn(target, new InvalidOperationException(
                        $"Shares a native address with {IL2CPP.il2cpp_method_get_name_(method)}."));
                }
            }
        }
    }

    private static IntPtr ResolveAddress(Target target)
    {
        MethodInfo method = AccessTools.DeclaredMethod(target.Type, target.Name, target.Parameters);
        if (method == null || method.IsStatic || method.ReturnType != target.ReturnType)
            throw new MissingMethodException(target.Type.FullName, target.Name);

        var field = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(method);
        if (field == null || !field.IsStatic || field.FieldType != typeof(IntPtr)
            || field.GetValue(null) is not IntPtr info || info == IntPtr.Zero)
            throw new InvalidOperationException("NativeMethodInfoPtr is unavailable.");

        var native = UnityVersionHandler.Wrap((Il2CppMethodInfo*)info);
        IntPtr address = *(IntPtr*)info;
        if (address == IntPtr.Zero || native.MethodPointer != address || native.Token == 0
            || native.ParametersCount != target.Parameters.Length
            || !string.Equals(Marshal.PtrToStringUTF8(native.Name), target.Name, StringComparison.Ordinal))
            throw new InvalidOperationException("Native MethodInfo does not match the target.");

        target.MethodInfo = info;
        return address;
    }

    internal static bool TryInstall<T>(Target target, T callback, out T original)
        where T : Delegate
    {
        original = null;
        IntPtr address = target.Address;
        if (address == IntPtr.Zero) return false; // Preflight already logged the binding failure.

        lock (InstalledTargets)
        {
#if ANDROID
                NativeHook<T> detour = null;
#else
                INativeDetour detour = null;
#endif
            bool reserved = false, applyStarted = false;
            try
            {
                reserved = InstalledTargets.Add(address);
                if (!reserved)
                    throw new InvalidOperationException($"Native address 0x{address.ToInt64():X} is already reserved.");

#if ANDROID
                IntPtr callbackPtr = Marshal.GetFunctionPointerForDelegate(callback);
                if (callbackPtr == IntPtr.Zero)
                    throw new InvalidOperationException("Managed callback pointer is unavailable.");
                detour = new NativeHook<T>(address, callbackPtr);
                Roots.Add((detour, callback));
                // Attach can modify the entry before reporting failure. Keep the root and reservation thereafter.
                applyStarted = true;
                detour.Attach();
                original = detour.Trampoline;
                if (!detour.IsHooked || original == null)
                {
                    if (detour.IsHooked)
                        try { detour.Detach(); } catch { }
                    throw new InvalidOperationException("Detour Attach did not provide an active trampoline.");
                }
#else
                detour = INativeDetour.Create(address, callback);
                if (detour == null || !detour.IsValid)
                    throw new InvalidOperationException("Detour creation returned an invalid handle.");
                if (detour.OriginalMethodPtr != address)
                    throw new InvalidOperationException("Detour backend redirected the native entry.");
                T trampoline = detour.GenerateTrampoline<T>();
                if (trampoline == null)
                    throw new InvalidOperationException("Original trampoline is unavailable.");

                Roots.Add((detour, callback));
                // Applying the hook can expose the callback immediately.
                original = trampoline;
                applyStarted = true;
                detour.Apply();
                if (!detour.IsApplied)
                    throw new InvalidOperationException("Detour Apply did not commit.");
#endif
                try
                {
                    KingdomEnhancedPlugin.Instance?.LogSource.LogInfo(
                        $"[NativeDetour] installed {target.Type.Name}.{target.Name} @ 0x{address.ToInt64():X}");
                }
                catch { }
                return true;
            }
            catch (Exception error)
            {
#if ANDROID
                if (!applyStarted && reserved) InstalledTargets.Remove(address);
                else if (original == null && detour != null && detour.TrampolineHandle != IntPtr.Zero)
                {
                    try { original = detour.Trampoline ?? Marshal.GetDelegateForFunctionPointer<T>(detour.TrampolineHandle); }
                    catch { }
                }
#else
                // The backend can throw after patching the entry but before setting IsApplied.
                // Keep the callback, trampoline and reservation after any Apply attempt.
                if (!applyStarted)
                {
                    try
                    {
                        detour?.Dispose();
                        if (reserved) InstalledTargets.Remove(address);
                    }
                    catch (Exception cleanupError) { Warn(target, cleanupError); }
                }
#endif

                Warn(target, error);
                return false;
            }
        }
    }

    private static void Warn(Target target, Exception error)
    {
        try
        {
            KingdomEnhancedPlugin.Instance?.LogSource.LogWarning($"[NativeDetour] {target.Type.Name}.{target.Name}: {error.Message}");
        }
        catch { }
    }
}
#endif
