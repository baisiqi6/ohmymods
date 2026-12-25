using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingdomEnhancedMod;
using Mono.Cecil;
using Mono.Cecil.Cil;
using OhMyMods.PublicizerPatcher;

internal static class Program
{
    private static int Main()
    {
        var tests = new Action[] { SharedArrays, ArrayNullsAndBounds, ManagedIdentity, PointerExtensions, InteropShims,
            StateMachineReflection, ExplicitInterfaceReflection, BclHelpers, BclRedirects, PublicizerVisibility,
            ListVersion, FramePacing, CachedPointerRead, RecentIdentity,
            MacMonoHotPathMatchesGame, MacMonoHotPathSkipsDrift, MacMonoHotPathSkipsSynthetic };
        int failures = 0;
        foreach (var test in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {test.Method.Name}");
            }
            catch (Exception failure)
            {
                failures++;
                Console.Error.WriteLine($"FAIL {test.Method.Name}: {failure}");
            }
        }
        Console.WriteLine($"MonoCompatTests: {tests.Length - failures}/{tests.Length} passed");
        return failures == 0 ? 0 : 1;
    }

    private static void SharedArrays()
    {
        int[] backing = { 1, 2, 3 };
        Il2CppStructArray<int> values = backing;
        Check(values.Length == 3 && values.Count == 3, "Struct wrapper length and count");
        values[1L] = 9;
        backing[0] = 7;
        Check(backing[1] == 9 && values[0] == 7, "Changes are visible through both views");
        Check(ReferenceEquals(values.ToArray(), backing) && ReferenceEquals((int[])values, backing),
            "ToArray and implicit conversion use the original backing array");
        Il2CppStructArray<int> anotherView = backing;
        Check(values.Pointer == backing.Pointer && anotherView.Pointer == values.Pointer,
            "Independent views preserve the backing array's identity");

        var copied = new int[5];
        values.CopyTo(copied, 1L);
        Check(copied.SequenceEqual(new[] { 0, 7, 9, 3, 0 }), "CopyTo with a destination offset");
        Check(((IEnumerable)values).Cast<int>().SequenceEqual(new[] { 7, 9, 3 }), "Non-generic enumeration");
        Check(values.SequenceEqual(new[] { 7, 9, 3 }), "Generic enumeration");

        object[] references = { new object(), null };
        Il2CppReferenceArray<object> wrappedReferences = references;
        Check(ReferenceEquals((object[])wrappedReferences, references), "Reference wrapper preserves backing");
        wrappedReferences[1] = references[0];
        Check(ReferenceEquals(references[0], references[1]), "Reference writes reach backing");

        string[] strings = { "first" };
        Il2CppStringArray wrappedStrings = strings;
        Check(ReferenceEquals((string[])wrappedStrings, strings), "String wrapper preserves backing");
        wrappedStrings[0] = null;
        Check(strings[0] == null, "String wrapper preserves null elements");
    }

    private static void ArrayNullsAndBounds()
    {
        Il2CppArrayBase<string> baseArray = (string[])null;
        Il2CppReferenceArray<object> references = (object[])null;
        Il2CppStructArray<int> values = (int[])null;
        Il2CppStringArray strings = (string[])null;
        Check(baseArray == null && references == null && values == null && strings == null,
            "Null arrays stay null when wrapped");
        Check((string[])baseArray == null && (object[])references == null && (int[])values == null && (string[])strings == null,
            "Null wrappers convert back to null arrays");

        Check(new Il2CppArrayBase<int>(0).Count == 0, "A zero-length wrapper stays distinct from null");
        Check(new Il2CppReferenceArray<object>(1L)[0L] == null, "Long-length reference array is zero-initialized");
        Check(new Il2CppStringArray(2).Length == 2, "Int-length string array");
        var allocated = new Il2CppStructArray<int>(2L);
        Check(allocated[1] == 0, "Long-length struct array is zero-initialized");
        Expect<IndexOutOfRangeException>(() => _ = allocated[1L << 32]);
        Expect<IndexOutOfRangeException>(() => allocated[-1] = 1);
        Expect<ArgumentException>(() => allocated.CopyTo(new int[1], 0));
    }

    private static void ManagedIdentity()
    {
        Check(MonoObjectIdentity.Ptr((object)null) == IntPtr.Zero && MonoObjectIdentity.Ptr((UnityEngine.Object)null) == IntPtr.Zero,
            "Null uses the zero sentinel through both overloads");

        var lifecycle = new UnityEngine.Object(-123);
        IntPtr liveId = MonoObjectIdentity.Ptr(lifecycle);
        Check(liveId == unchecked((IntPtr)(uint)-123), "Live Unity object uses zero-extended instance ID");
        lifecycle.Destroyed = true;
        Check(lifecycle == null && lifecycle.GetInstanceID() == 0,
            "A destroyed Unity 6 object compares equal to null and returns 0 from GetInstanceID()");
        Check(MonoObjectIdentity.Ptr(lifecycle) == liveId &&
              MonoObjectIdentity.Ptr((object)lifecycle) == liveId,
            "Destroyed Unity objects retain their first-observed identity key through both overloads");

        var bornDestroyed = new UnityEngine.Object(-456) { Destroyed = true };
        IntPtr bornDestroyedKey = MonoObjectIdentity.Ptr(bornDestroyed);
        Check(bornDestroyedKey != IntPtr.Zero && MonoObjectIdentity.Ptr((object)bornDestroyed) == bornDestroyedKey,
            "Already-destroyed Unity objects get a stable non-zero fallback key");

        object first = new Version(1, 2);
        object second = new Version(1, 2);
        IntPtr id = MonoObjectIdentity.Ptr(first);
        Check((id.ToInt64() & 0x4000_0000_0000_0000L) != 0 && id.ToInt64() > bornDestroyedKey.ToInt64(),
            "Managed ID uses monotonic sequence with bit 62 set");
        Check(MonoObjectIdentity.Ptr(first) == id && MonoObjectIdentity.Same(first, first), "Identity is stable");
        Check(MonoObjectIdentity.TryKey(first, out IntPtr key) && key == id, "TryKey returns the same identity");
        Check(!MonoObjectIdentity.TryKey(null, out key) && key == IntPtr.Zero, "TryKey signals a null input");
        Check(MonoObjectIdentity.Ptr(second).ToInt64() > id.ToInt64() && !MonoObjectIdentity.Same(first, second),
            "Value-equal managed references have unique monotonic IDs");
        Check(MonoObjectIdentity.Ptr(42) == IntPtr.Zero && MonoObjectIdentity.Ptr((1, 2)) == IntPtr.Zero,
            "Boxed structs never receive managed IDs");
        Check(!MonoObjectIdentity.Same((object)42, (object)42), "Different boxes cannot match by a zero ID");
    }

    private static void PointerExtensions()
    {
        object missing = null;
        UnityEngine.Object missingUnity = null;
        Check(missing.Pointer == IntPtr.Zero && missingUnity.Pointer == IntPtr.Zero &&
            missingUnity.m_CachedPtr == IntPtr.Zero, "Null extension sentinels");

        var managed = Enumerable.Range(0, 10_000).Select(_ => new ProgramMarker()).ToArray();
        var keys = new HashSet<IntPtr>(managed.Select(obj => obj.Pointer));
        Check(keys.Count == managed.Length && !keys.Contains(IntPtr.Zero), "10,000 distinct managed identities");
        foreach (int id in new[] { int.MinValue, -1, 1, int.MaxValue })
        {
            var obj = new UnityEngine.Object(id);
            Check(obj.Pointer == (IntPtr)unchecked((uint)id) && !keys.Contains(obj.Pointer),
                "Signed Unity ID is zero-extended into a disjoint key range");
            Check(obj.m_CachedPtr == obj.Pointer, "Live cached identity matches Pointer");
            obj.Destroyed = true;
            Check(obj.GetInstanceID() == 0 && obj.m_CachedPtr == IntPtr.Zero && obj.Pointer == (IntPtr)unchecked((uint)id),
                "Destroyed object loses liveness and GetInstanceID() but retains cached Pointer identity");
        }

        var zeroId = new UnityEngine.Object(0);
        Check(zeroId.Pointer != IntPtr.Zero && keys.Add(zeroId.Pointer) &&
            ((object)zeroId).Pointer == zeroId.Pointer && zeroId.m_CachedPtr == zeroId.Pointer,
            "Zero-ID Unity stubs fall back to a stable managed key");
    }

    private static void ListVersion()
    {
        var list = new List<int>();
        int before = MonoListVersion<int>.Read(list);
        list.Add(7);
        Check(MonoListVersion<int>.Read(list) == before + 1, "Add increments the list version once");
        list.Clear();
        Check(MonoListVersion<int>.Read(list) == before + 2, "Clear increments the list version once");
    }

    private static void FramePacing()
    {
        Check(MonoFramePacing.DecidePacing(true, 60d, true, 1f, 2, 75) == null, "60 Hz stays under native control");
        Check(MonoFramePacing.DecidePacing(true, 65d, true, 1f, 2, 75) == null, "65 Hz stays under native control");
        Check(MonoFramePacing.DecidePacing(true, 120d, true, 1f, 2, 75) == (0, -1), "High-refresh play is uncapped");
        Check(MonoFramePacing.DecidePacing(true, 120d, true, 0f, 2, 75) == (0, 60), "Paused play is capped at 60");
        Check(MonoFramePacing.DecidePacing(true, 120d, false, 1f, 2, 75) == (0, 60), "Menus and loading are capped at 60");
        Check(MonoFramePacing.DecidePacing(false, 120d, true, 1f, 2, 75) == (2, 75), "Disable restores native settings");
    }

    private sealed class CachedPointerFixture
    {
        private IntPtr m_CachedPtr;
        internal void SetPointer(IntPtr value) => m_CachedPtr = value;
    }

    private static void CachedPointerRead()
    {
        var read = MonoFastRead.CompileCachedPtr<CachedPointerFixture>();
        var obj = new CachedPointerFixture();
        Check(read != null && read(obj) == IntPtr.Zero, "Compiled reader sees an empty private cached pointer");
        var pointer = new IntPtr(0x12345678);
        obj.SetPointer(pointer);
        Check(read(obj) == pointer, "Compiled reader sees the exact native pointer");
        obj.SetPointer(IntPtr.Zero);
        Check(read(obj) == IntPtr.Zero, "Compiled reader sees the pointer cleared on the same object");
        var stub = new UnityEngine.Object(123);
        Check(MonoFastRead.IsLive(stub) && !MonoFastRead.IsLive(null), "Stub liveness uses Unity null semantics");
        stub.Destroyed = true;
        Check(!MonoFastRead.IsLive(stub), "Stub liveness clears on destruction");
    }

    private static void RecentIdentity()
    {
        var first = new UnityEngine.Object(-21);
        var second = new UnityEngine.Object(22);
        var firstKey = MonoObjectIdentity.Key(first);
        var secondKey = MonoObjectIdentity.Key(second);
        first.Destroyed = true;
        for (int i = 0; i < 10; i++)
        {
            Check(MonoObjectIdentity.Key(first) == firstKey, "First recent object retains its original key");
            Check(MonoObjectIdentity.Key(second) == secondKey, "Second recent object retains its original key");
        }
        _ = MonoObjectIdentity.Key(new object());
        _ = MonoObjectIdentity.Key(new object());
        Check(MonoObjectIdentity.Key(first) == firstKey && MonoObjectIdentity.Key(second) == secondKey,
            "Evicted recent objects retain their first-observed keys");
    }

    private static void InteropShims()
    {
        IEnumerator routine = new[] { 5 }.GetEnumerator();
        Check(ReferenceEquals(routine.WrapToIl2Cpp(), routine) && routine.MoveNext() && (int)routine.Current == 5,
            "Coroutine wrapper preserves the enumerator");
        Check(((IEnumerator)null).WrapToIl2Cpp() == null, "Null coroutine passes through");
        Check(Il2CppType.Of<Il2CppSystem.String>() == typeof(string), "System alias and Il2CppType.Of");
        Check(ClassInjector.IsTypeRegisteredInIl2Cpp<ProgramMarker>() &&
              ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(ProgramMarker)), "Managed types already exist");
        ClassInjector.RegisterTypeInIl2Cpp<ProgramMarker>();
        ClassInjector.RegisterTypeInIl2Cpp(typeof(ProgramMarker));
        ClassInjector.RegisterTypeInIl2Cpp(typeof(ProgramMarker), new RegisterTypeOptions { Interfaces = new[] { typeof(IDisposable) } });
        Check(Attribute.IsDefined(typeof(ProgramMarker), typeof(HideFromIl2CppAttribute)) &&
            ((AttributeUsageAttribute)Attribute.GetCustomAttribute(typeof(HideFromIl2CppAttribute),
                typeof(AttributeUsageAttribute))).ValidOn == AttributeTargets.All, "HideFromIl2Cpp supports all targets");

        var target = new Version(1, 2);
        Func<string> method = target.ToString;
        Check(ReferenceEquals(method, DelegateSupport.ConvertDelegate<Func<string>>(method)), "Preserves existing delegate");
        var converted = DelegateSupport.ConvertDelegate<DescribeVersion>(method);
        Check(converted() == "1.2" && ReferenceEquals(converted.Target, target) && converted.Method == method.Method,
            "Converts a bound method with the same signature");

        object value = "test";
        Check(ReferenceEquals(value.TryCast<string>(), value) && ReferenceEquals(value.Cast<string>(), value),
            "Compatible casts preserve references");
        Check(value.TryCast<ProgramMarker>() == null, "TryCast returns null on a type mismatch");
        Expect<InvalidCastException>(() => value.Cast<ProgramMarker>());
        Check(((object)42).Unbox<int>() == 42, "Unboxes a value");
    }

    private static void StateMachineReflection()
    {
        var host = typeof(Program);
        var hidden = MonoStateMachineHelper.ResolveMoveNext(host, nameof(PrivateMachine));
        Check(hidden.IsPrivate && hidden.DeclaringType == typeof(PrivateMachine), "Finds a private parameterless MoveNext");
        var visible = MonoStateMachineHelper.ResolveMoveNext(host, nameof(PublicMachine));
        Check(visible.IsPublic && visible.DeclaringType == typeof(PublicMachine), "Finds a public MoveNext");
        Expect<MissingMethodException>(() => MonoStateMachineHelper.ResolveMoveNext(host, nameof(ProgramMarker)));
        Expect<MissingMethodException>(() => MonoStateMachineHelper.ResolveMoveNext(host, "MissingMachine"));

        var unique = MonoStateMachineHelper.ResolveMoveNextByMethod(host, "Absent", nameof(UniqueIterator));
        Check(unique.DeclaringType.Name.StartsWith("<UniqueIterator>d__", StringComparison.Ordinal),
            "Resolves a unique iterator by method name");
        Expect<MissingMethodException>(() => MonoStateMachineHelper.ResolveMoveNextByMethod(host, "Unique"));
        Expect<System.Reflection.AmbiguousMatchException>(() =>
            MonoStateMachineHelper.ResolveMoveNextByMethod(host, nameof(OverloadedIterator)));
        Check(MonoStateMachineHelper.ResolveMoveNextByMethod(host, unique.DeclaringType.Name, nameof(OverloadedIterator)) == unique,
            "Exact nested name takes precedence over an ambiguous method name");

        var instance = new PrivateMachine();
        MonoStateMachineHelper.SetField(instance, "_value", 7);
        Check(MonoStateMachineHelper.GetField<int>(instance, "_value") == 7, "Reads and writes a private field");
        MonoStateMachineHelper.SetField(instance, "_value", 0);
        Check(!instance.IsSet, "Cached FieldInfo continues to write the same field");
        Expect<MissingFieldException>(() => MonoStateMachineHelper.GetField<int>(instance, "Missing"));
    }

    private interface IApplyData
    {
        void ApplyData(object value);
    }

    private class ExplicitDataOwner : IApplyData
    {
        public object Applied { get; private set; }
        public void ApplyData(object value) => throw new InvalidOperationException("Wrong method");
        void IApplyData.ApplyData(object value) => Applied = value;
    }

    private sealed class DerivedDataOwner : ExplicitDataOwner { }

    private static void ExplicitInterfaceReflection()
    {
        var target = new DerivedDataOwner();
        var method = MonoStateMachineHelper.ResolveExplicitInterfaceMethod(
            target.GetType(), typeof(IApplyData), nameof(IApplyData.ApplyData));
        Check(method.IsPrivate && method.DeclaringType == typeof(ExplicitDataOwner),
            "Resolves the inherited explicit implementation even with a same-name public method");
        object marker = new();
        method.Invoke(target, new[] { marker });
        Check(ReferenceEquals(marker, target.Applied), "The resolved interface slot applies the data");
        Expect<MissingMethodException>(() => MonoStateMachineHelper.ResolveExplicitInterfaceMethod(
            target.GetType(), typeof(IApplyData), "Absent"));
        Expect<ArgumentException>(() => MonoStateMachineHelper.ResolveExplicitInterfaceMethod(
            typeof(ProgramMarker), typeof(IApplyData), nameof(IApplyData.ApplyData)));
    }

    private static void BclHelpers()
    {
        byte[] input = Encoding.ASCII.GetBytes("abc");
        Check(MonoBclCompat.ComputeSha256Hex(input) ==
            "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", "SHA-256 uppercase hex");
        Check(MonoBclCompat.GetCurrentProcessId() == Environment.ProcessId, "Current process ID");
    }

    private static void BclRedirects()
    {
        var netstandard = BclAssemblyRedirects.Resolve("System.Buffers");
        Check(netstandard?.GetName().Name == "netstandard", "Resolves to netstandard");
        foreach ((string name, string version, string token) in new[]
        {
            ("System.Buffers", "4.0.2.0", "cc7b13ffcd2ddd51"),
            ("System.Threading.Tasks.Extensions", "4.2.0.1", "cc7b13ffcd2ddd51"),
            ("System.Numerics.Vectors", "4.1.4.0", "b03f5f7f11d50a3a")
        })
        {
            string fullName = $"{name}, Version={version}, Culture=neutral, PublicKeyToken={token}";
            Check(BclAssemblyRedirects.ShouldRedirect(name) && BclAssemblyRedirects.ShouldRedirect(fullName), name);
            Check(ReferenceEquals(netstandard, BclAssemblyRedirects.Resolve(name)) &&
                ReferenceEquals(netstandard, BclAssemblyRedirects.Resolve(fullName)), $"Cached redirect for {name}");
        }
        foreach (string name in new[] { null, "", "System.Memory", "System.Text.Json", "system.buffers",
            "System.Buffers.Extra", "System.Buffers\0", "System.Buffers, Version=oops", "System.Buffers, Culture" })
        {
            Check(!BclAssemblyRedirects.ShouldRedirect(name) && BclAssemblyRedirects.Resolve(name) == null,
                $"Reject non-target or malformed name '{name}'");
        }

        var guard = typeof(BclAssemblyRedirects).GetField("_resolving",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Check(guard.IsDefined(typeof(ThreadStaticAttribute), false), "Guard is local to the resolver thread");
        guard.SetValue(null, true);
        try { Check(BclAssemblyRedirects.Resolve("System.Buffers") == null, "Nested resolution is ignored"); }
        finally { guard.SetValue(null, false); }
        Check(ReferenceEquals(netstandard, BclAssemblyRedirects.Resolve("System.Buffers")), "Guard releases after resolution");
    }

    private static void PublicizerVisibility()
    {
        using var assembly = CreateAssembly("Assembly-CSharp");
        var module = assembly.MainModule;
        var type = new TypeDefinition("Test", "Target", TypeAttributes.NotPublic, module.TypeSystem.Object);
        module.Types.Add(type);
        var nested = new TypeDefinition("", "Nested", TypeAttributes.NestedPrivate, module.TypeSystem.Object);
        type.NestedTypes.Add(nested);

        const MethodAttributes flags = MethodAttributes.Virtual | MethodAttributes.Final |
            MethodAttributes.NewSlot | MethodAttributes.HideBySig;
        var ordinary = new MethodDefinition("Ordinary", MethodAttributes.Private | flags, module.TypeSystem.Void);
        var explicitMethod = new MethodDefinition("Test.IExample.Call", MethodAttributes.Private | flags, module.TypeSystem.Void);
        var iface = new TypeReference("Test", "IExample", module, module);
        explicitMethod.Overrides.Add(new MethodReference("Call", module.TypeSystem.Void, iface) { HasThis = true });
        var initializer = new MethodDefinition(".cctor",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
            module.TypeSystem.Void);
        var getter = new MethodDefinition("get_Value", MethodAttributes.Private | MethodAttributes.SpecialName,
            module.TypeSystem.Int32);
        type.Methods.Add(ordinary);
        type.Methods.Add(explicitMethod);
        type.Methods.Add(initializer);
        type.Methods.Add(getter);

        var instance = Field("instance", FieldAttributes.Private);
        var serialized = Field("serialized", FieldAttributes.Private, "SerializeField");
        var serializedReference = Field("serializedReference", FieldAttributes.Private, "SerializeReference");
        var staticField = Field("staticField", FieldAttributes.Private | FieldAttributes.Static);
        var literal = Field("literal", FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.Literal);
        var alreadyPublic = Field("alreadyPublic", FieldAttributes.Public);
        var handler = Field("Changed", FieldAttributes.Private);
        type.Events.Add(new EventDefinition("Changed", EventAttributes.None, handler.FieldType));
        var island = new TypeDefinition("", "IslandSaveData", TypeAttributes.Public, module.TypeSystem.Object);
        module.Types.Add(island);
        var capacity = new FieldDefinition("MAX_BIOME_ISLANDS",
            FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.InitOnly, module.TypeSystem.Int32);
        island.Fields.Add(capacity);

        Check(AssemblyVisibility.Apply(assembly), "Assembly-CSharp is targeted");
        Check(type.IsPublic && nested.IsNestedPublic && !module.Types[0].IsPublic, "Top-level and nested visibility");
        Check(ordinary.Attributes == (MethodAttributes.Public | flags), "Method flags survive publicizing");
        Check(explicitMethod.IsPrivate && explicitMethod.HasOverrides, "Explicit override visibility is preserved");
        Check(initializer.IsPrivate && getter.IsPublic, "Static constructor stays private and property accessor is exposed");
        Check(instance.IsPublic && instance.IsNotSerialized, "Newly public instance field stays out of serialization");
        Check(handler.IsPrivate, "Managed events keep their backing fields private");
        Check(capacity.IsPublic && capacity.IsStatic && !capacity.IsInitOnly,
            "The extension island table builder reads a writable capacity");
        foreach (var field in new[] { serialized, serializedReference, staticField, literal, alreadyPublic })
            Check(field.IsPublic && !field.IsNotSerialized, $"Serialization flags for {field.Name}");

        using var firstpass = CreateAssembly("Assembly-CSharp-firstpass");
        var firstpassType = new TypeDefinition("Test", "Untouched", TypeAttributes.NotPublic);
        firstpass.MainModule.Types.Add(firstpassType);
        Check(!AssemblyVisibility.Apply(firstpass) && !firstpassType.IsPublic, "Firstpass is untouched");

        FieldDefinition Field(string name, FieldAttributes attributes, string serializeAttr = null)
        {
            var field = new FieldDefinition(name, attributes, module.TypeSystem.Int32);
            if (serializeAttr != null)
            {
                var attribute = new TypeReference("UnityEngine", serializeAttr, module, module);
                field.CustomAttributes.Add(new CustomAttribute(new MethodReference(".ctor", module.TypeSystem.Void, attribute)));
            }
            type.Fields.Add(field);
            return field;
        }
    }

    private static AssemblyDefinition CreateAssembly(string name)
        => AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, new Version(1, 0)), name, ModuleKind.Dll);

    private static string ResolveMacMonoManagedDir()
    {
        const string ManagedRel = "KingdomTwoCrowns.app/Contents/Resources/Data/Managed";
        string root = Environment.GetEnvironmentVariable("OHMYMODS_MAC253_ROOT");
        if (!string.IsNullOrWhiteSpace(root)) return Path.Combine(root, ManagedRel);
        root = Environment.GetEnvironmentVariable("OHMYMODS_MAC247_ROOT");
        if (!string.IsNullOrWhiteSpace(root)) return Path.Combine(root, ManagedRel);
        string preferred = Path.Combine("/Applications/ohmymods-253-mono", ManagedRel);
        if (File.Exists(Path.Combine(preferred, "Assembly-CSharp.dll"))) return preferred;
        return Path.Combine("/Applications/ohmymods-247-mono", ManagedRel);
    }

    private static void MacMonoHotPathMatchesGame()
    {
        using var resolver = new DefaultAssemblyResolver();
        using var game = TryReadMacMonoGame(resolver);
        if (game == null) { Console.WriteLine("SKIP (Mac 2.5.3/2.4.7 Assembly-CSharp.dll not present)"); return; }
        Check(AssemblyVisibility.Apply(game), "Run the visibility pass before the hot path pass");
        var before = WriteAssembly(game);
        var disabled = MacMonoHotPath.Apply(game, enabled: false);
        Check(disabled.Count == 5 && disabled.Values.All(x => !x) && before.SequenceEqual(WriteAssembly(game)),
            "The A/B switch should skip all five rules without edits");

        var results = MacMonoHotPath.Apply(game);
        Console.WriteLine(string.Join(", ", results.Select(x => x.Key + "=" + (x.Value ? "applied" : "skipped"))));
        Check(results.Count == 5 && results.Values.All(x => x), "All five rules should match Mac 2.5.3/2.4.7");

        using var patchedStream = new MemoryStream(WriteAssembly(game));
        using var patched = AssemblyDefinition.ReadAssembly(patchedStream, new ReaderParameters { AssemblyResolver = resolver });
        var render = patched.MainModule.GetType("KingdomRenderPipeline");
        var cache = render.Fields.Single(f => f.Name == "_kemCachedCameras");
        Check(cache.IsPrivate && cache.IsStatic && cache.IsNotSerialized
            && cache.FieldType.FullName == "UnityEngine.Camera[]", "Camera array cache is private static and nonserialized");
        var renderList = render.Methods.Single(m => m.Name == "Render" && m.Parameters[1].ParameterType is GenericInstanceType);
        Check(renderList.IsFamily && renderList.IsVirtual && !renderList.IsNewSlot
            && renderList.Body.ExceptionHandlers.Single().HandlerType == ExceptionHandlerType.Finally
            && HasCall(renderList, "System.Array", "Clear"), "List override clears the borrowed array in finally");
        Check(!HasCall(render.Methods.Single(m => m.Name == "ClearTexture"), "System.String", "Concat"),
            "ClearTexture drops the concatenation");
        var main = render.Methods.Single(m => m.Name == "RenderMainCam");
        var water = main.Body.Instructions.Single(i => Equals(i.Operand, "Temp Water RT"));
        Check(water.Next.Next.Next.Next.Operand is MethodReference clear && clear.Name == "Clear"
            && !HasCall(main, "UnityEngine.Rendering.ScriptableRenderContext", "Submit")
            && HasCall(render.Methods.Single(m => m.Name == "DrawCamera"), "UnityEngine.Rendering.ScriptableRenderContext", "Submit"),
            "Water Blit follows Clear and DrawCamera owns Submit");
        var seasonUpdate = patched.MainModule.GetType("World").Methods.Single(m => m.Name == "UpdateSeasonValues");
        Check(!seasonUpdate.Body.HasExceptionHandlers && !HasCall(seasonUpdate, "System.Array", "GetEnumerator")
            && seasonUpdate.Body.Instructions.Any(i => i.OpCode == OpCodes.Ldelem_Any)
            && seasonUpdate.Body.Instructions.All(i => i.OpCode != OpCodes.Unbox_Any),
            "Season updates use typed indexed reads");

        var renderCalls = renderList.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>();
        foreach (var call in renderCalls)
            Check(call.Resolve() != null, "Resolvable camera override call " + call.FullName);

        foreach (var type in patched.MainModule.GetTypes())
        foreach (var method in type.Methods)
        {
            if (!method.HasBody) continue;
            CheckInstructionTargets(method);
        }

        foreach (var method in new[] { renderList, main, seasonUpdate,
            render.Methods.Single(m => m.Name == "ClearTexture"),
            patched.MainModule.GetType("Scanner").Methods.Single(m => m.Name == "GetClosest" && m.Parameters.Count == 1),
            patched.MainModule.GetType("Parallax2D").Methods.Single(m => m.Name == "OnCameraPreCull") })
            CheckEvaluationStack(method);

        static bool HasCall(MethodDefinition method, string type, string name)
            => method.Body.Instructions.Any(i => i.Operand is MethodReference m && m.DeclaringType.FullName == type && m.Name == name);
    }

    private static void CheckEvaluationStack(MethodDefinition method)
    {
        var body = method.Body;
        var pending = new Queue<(Instruction Instruction, int Depth)>();
        var seen = new Dictionary<Instruction, int>();
        pending.Enqueue((body.Instructions[0], 0));
        foreach (var handler in body.ExceptionHandlers)
        {
            Check(handler.HandlerType == ExceptionHandlerType.Finally, "Only finally is expected in rewritten bodies");
            pending.Enqueue((handler.HandlerStart, 0));
        }
        while (pending.TryDequeue(out var next))
        {
            var (i, depth) = next;
            Check(i != null && depth >= 0 && depth <= body.MaxStackSize, "Valid stack depth in " + method.FullName);
            if (seen.TryGetValue(i, out int previous))
            {
                Check(previous == depth, "Matching stack depths at branch joins in " + method.FullName);
                continue;
            }
            seen.Add(i, depth);

            var code = i.OpCode.Code;
            int pop = i.OpCode.StackBehaviourPop switch
            {
                StackBehaviour.PopAll => depth,
                StackBehaviour.Varpop when code == Code.Ret => method.ReturnType.MetadataType == MetadataType.Void ? 0 : 1,
                StackBehaviour.Varpop when i.Operand is MethodReference called
                    => called.Parameters.Count + (called.HasThis && code != Code.Newobj ? 1 : 0),
                var fixedPop => StackCount(fixedPop)
            };
            int push = i.OpCode.StackBehaviourPush == StackBehaviour.Varpush && i.Operand is MethodReference callee
                ? (callee.ReturnType.MetadataType == MetadataType.Void ? 0 : 1)
                : StackCount(i.OpCode.StackBehaviourPush);
            Check(depth >= pop, "No stack underflow at " + i + " in " + method.FullName);
            depth += push - pop;

            if (i.Operand is Instruction target) pending.Enqueue((target, depth));
            if (i.Operand is Instruction[] targets)
                foreach (var destination in targets) pending.Enqueue((destination, depth));
            if (i.OpCode.FlowControl is FlowControl.Branch or FlowControl.Return or FlowControl.Throw)
            {
                if (i.OpCode.FlowControl == FlowControl.Return)
                    Check(depth == 0, "Empty stack at return in " + method.FullName);
                continue;
            }
            pending.Enqueue((i.Next, depth));
        }

        static int StackCount(StackBehaviour behavior) => behavior switch
        {
            StackBehaviour.Pop0 or StackBehaviour.Push0 => 0,
            StackBehaviour.PopAll or StackBehaviour.Varpop or StackBehaviour.Varpush
                => throw new InvalidOperationException("Unexpected variable stack behavior " + behavior),
            _ => behavior.ToString().Count(c => c == '_') + 1
        };
    }

    private static void CheckInstructionTargets(MethodDefinition method)
    {
        var instructions = method.Body.Instructions;
        var offsets = new HashSet<int>(instructions.Select(i => i.Offset));
        Check(offsets.Count == instructions.Count && (instructions.Count == 0 || instructions[0].Offset == 0),
            "Unique, valid instruction offsets in " + method.FullName);
        foreach (var instruction in instructions)
        {
            if (instruction.OpCode.OperandType == OperandType.ShortInlineBrTarget)
            {
                Check(instruction.Operand is Instruction target && offsets.Contains(target.Offset)
                    && target.Offset - (instruction.Offset + instruction.GetSize()) is >= sbyte.MinValue and <= sbyte.MaxValue,
                    "Valid short branch in " + method.FullName);
            }
            else if (instruction.OpCode.OperandType == OperandType.InlineBrTarget)
            {
                Check(instruction.Operand is Instruction target && offsets.Contains(target.Offset), "Valid branch in " + method.FullName);
            }
            else if (instruction.OpCode.OperandType == OperandType.InlineSwitch)
            {
                Check(instruction.Operand is Instruction[] targets && targets.All(t => t != null && offsets.Contains(t.Offset)),
                    "Valid switch in " + method.FullName);
            }
        }
        foreach (var handler in method.Body.ExceptionHandlers)
        {
            Check(handler.TryStart != null && offsets.Contains(handler.TryStart.Offset)
                && handler.HandlerStart != null && offsets.Contains(handler.HandlerStart.Offset)
                && (handler.TryEnd == null || offsets.Contains(handler.TryEnd.Offset))
                && (handler.HandlerEnd == null || offsets.Contains(handler.HandlerEnd.Offset))
                && (handler.HandlerType != ExceptionHandlerType.Filter || handler.FilterStart != null && offsets.Contains(handler.FilterStart.Offset)),
                "Valid exception handler boundaries in " + method.FullName);
        }
    }

    private static void MacMonoHotPathSkipsDrift()
    {
        using var resolver = new DefaultAssemblyResolver();
        using var game = TryReadMacMonoGame(resolver);
        if (game == null) { Console.WriteLine("SKIP (Mac 2.5.3/2.4.7 Assembly-CSharp.dll not present)"); return; }
        var pipeline = game.MainModule.GetType("KingdomRenderPipeline");
        var clear = pipeline.Methods.Single(m => m.Name == "ClearTexture");
        clear.Body.Instructions[5].Operand = "Different name";
        pipeline.Methods.Single(m => m.Name == "Render").Body.Instructions[0].OpCode = OpCodes.Ldc_I4_1;

        // A change in DrawCamera alone must also prevent the water-buffer edit in RenderMainCam.
        var draw = pipeline.Methods.Single(m => m.Name == "DrawCamera");
        var submit = draw.Body.Instructions.Single(i => i.Operand is MethodReference m && m.Name == "Submit");
        submit.Previous.OpCode = OpCodes.Nop;
        submit.Previous.Operand = null;
        submit.OpCode = OpCodes.Nop;
        submit.Operand = null;

        game.MainModule.GetType("World").Methods.Single(m => m.Name == "UpdateSeasonValues")
            .Body.Instructions[2].OpCode = OpCodes.Ldc_I4_3;
        // Parallax drift also leaves an otherwise matching Scanner unchanged.
        game.MainModule.GetType("Parallax2D").Methods.Single(m => m.Name == "OnCameraPreCull")
            .Body.Instructions[19].Operand = 2f;
        CheckHotPathSkipped(game);
    }

    private static void MacMonoHotPathSkipsSynthetic()
    {
        using var game = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("Assembly-CSharp", new Version(1, 0)),
            "Assembly-CSharp", ModuleKind.Dll);
        var module = game.MainModule;
        var voidType = module.TypeSystem.Void;
        var gameObject = Ref("UnityEngine.GameObject");
        var context = Ref("UnityEngine.Rendering.ScriptableRenderContext");
        var camera = Ref("UnityEngine.Camera");
        var list = new GenericInstanceType(Ref("System.Collections.Generic.List`1"));
        list.GenericArguments.Add(camera);
        var renderBase = AddType("UnityEngine.Rendering.RenderPipeline");
        var renderArray = AddMethod(renderBase, "Render", voidType, context, new ArrayType(camera));
        renderArray.Attributes = MethodAttributes.Family | MethodAttributes.Virtual | MethodAttributes.NewSlot;
        var renderList = AddMethod(renderBase, "Render", voidType, context, list);
        renderList.Attributes = renderArray.Attributes;

        var pipeline = AddType("KingdomRenderPipeline");
        pipeline.BaseType = renderBase;
        AddMethod(pipeline, "Render", voidType, context, new ArrayType(camera)).Attributes
            = MethodAttributes.Family | MethodAttributes.Virtual;
        AddMethod(pipeline, "ClearTexture", voidType, new ByReferenceType(context),
            Ref("UnityEngine.Rendering.RenderTargetIdentifier"), Ref("UnityEngine.Color"), module.TypeSystem.String);
        AddMethod(pipeline, "RenderMainCam", voidType, new ByReferenceType(context), camera,
            Ref("UnityEngine.Rendering.CullingResults"), Ref("MainCamera"));
        AddMethod(AddType("World"), "UpdateSeasonValues", voidType);
        AddMethod(AddType("Scanner"), "GetClosest", gameObject, module.TypeSystem.Boolean);
        AddMethod(AddType("Parallax2D"), "OnCameraPreCull", voidType, Ref("UnityEngine.Transform"), module.TypeSystem.Int32);
        CheckHotPathSkipped(game);

        TypeReference Ref(string name)
        {
            int separator = name.LastIndexOf('.');
            return new TypeReference(separator < 0 ? "" : name.Substring(0, separator),
                name.Substring(separator + 1), module, module);
        }

        TypeDefinition AddType(string name)
        {
            var reference = Ref(name);
            var type = new TypeDefinition(reference.Namespace, reference.Name, TypeAttributes.Public, module.TypeSystem.Object);
            module.Types.Add(type);
            return type;
        }

        MethodDefinition AddMethod(TypeDefinition owner, string name, TypeReference result, params TypeReference[] parameters)
        {
            var method = new MethodDefinition(name, MethodAttributes.Public, result);
            owner.Methods.Add(method);
            foreach (var type in parameters) method.Parameters.Add(new ParameterDefinition(type));
            var il = method.Body.GetILProcessor();
            if (result != voidType) il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ret);
            return method;
        }
    }

    private static void CheckHotPathSkipped(AssemblyDefinition game)
    {
        byte[] before = WriteAssembly(game);
        var results = MacMonoHotPath.Apply(game);
        Check(results.Count == 5 && results.Values.All(x => !x), "All five rules should skip mismatched IL");
        Check(before.SequenceEqual(WriteAssembly(game)), "Skipped rules leave IL and metadata intact");
    }

    private static AssemblyDefinition TryReadMacMonoGame(DefaultAssemblyResolver resolver)
    {
        string managedDir = ResolveMacMonoManagedDir();
        string dllPath = Path.Combine(managedDir, "Assembly-CSharp.dll");
        if (!File.Exists(dllPath)) return null;
        resolver.AddSearchDirectory(managedDir);
        return AssemblyDefinition.ReadAssembly(dllPath,
            new ReaderParameters { AssemblyResolver = resolver });
    }

    private static byte[] WriteAssembly(AssemblyDefinition assembly)
    {
        using var stream = new MemoryStream();
        assembly.Write(stream, new WriterParameters { Timestamp = 0 });
        return stream.ToArray();
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }

    private static void Expect<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException($"Expected {typeof(TException).Name}");
    }

    private sealed class PrivateMachine
    {
        private int _value = 0;
        internal bool IsSet => _value != 0;
        private bool MoveNext() => false;
        public bool MoveNext(int ignored) => false;
    }

    public sealed class PublicMachine
    {
        public bool MoveNext() => false;
    }

    private static IEnumerator UniqueIterator() { yield return null; }
    private static IEnumerator OverloadedIterator() { yield return 0; }
    private static IEnumerator OverloadedIterator(int value) { yield return value; }
    private delegate string DescribeVersion();

    [HideFromIl2Cpp]
    private sealed class ProgramMarker { }
}

namespace UnityEngine
{
    // Minimal Unity fake-null behavior for exercising the actual identity overloads on .NET.
    internal sealed class Object
    {
        private readonly int _instanceId;
        internal bool Destroyed { get; set; }

        internal Object(int instanceId) => _instanceId = instanceId;
        internal int GetInstanceID() => Destroyed ? 0 : _instanceId;

        public static bool operator ==(Object a, Object b)
            => ReferenceEquals(a, b)
                || (ReferenceEquals(a, null) && b.Destroyed)
                || (ReferenceEquals(b, null) && a.Destroyed);

        public static bool operator !=(Object a, Object b) => !(a == b);
        public static implicit operator bool(Object value) => value != null;
        public override bool Equals(object obj) => obj is Object other && this == other;
        public override int GetHashCode() => _instanceId;
    }
}
