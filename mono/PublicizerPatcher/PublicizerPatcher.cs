using Mono.Cecil;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using Assembly = System.Reflection.Assembly;
using AssemblyName = System.Reflection.AssemblyName;
#if BEPINEX_PRELOADER
using BepInEx.Preloader.Core.Patching;
#endif

namespace OhMyMods.PublicizerPatcher;

#if BEPINEX_PRELOADER
[PatcherPluginInfo("com.ohmymods.publicizer", "OhMyMods Publicizer Patcher", "11.15.1")]
public sealed class PublicizerPatcher : BasePatcher
{
    public override void Initialize() => BclAssemblyRedirects.Install();

    [TargetAssembly("Assembly-CSharp.dll")]
    public bool Publicize(AssemblyDefinition assembly)
    {
        if (!AssemblyVisibility.Apply(assembly)) return false;
        bool enabled = Environment.GetEnvironmentVariable("OHMYMODS_DISABLE_MACMONO_HOTPATH") != "1";
        var results = MacMonoHotPath.Apply(assembly, enabled);
        Log.LogInfo("MacMonoHotPath: " + string.Join(", ",
            results.Select(rule => rule.Key + "=" + (rule.Value ? "applied" : "skipped"))));
        return true;
    }
}
#endif

internal static class BclAssemblyRedirects
{
    private static int _installed;
    private static Assembly _netstandard;
    [ThreadStatic] private static bool _resolving;

    internal static void Install()
    {
        if (Interlocked.Exchange(ref _installed, 1) == 0)
            AppDomain.CurrentDomain.AssemblyResolve += (_, args) => Resolve(args.Name);
    }

    internal static bool ShouldRedirect(string name)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOf('\0') >= 0) return false;
        int comma = name.IndexOf(',');
        string simpleName = comma < 0 ? name : name.Substring(0, comma);
        if (simpleName is not ("System.Buffers" or "System.Threading.Tasks.Extensions" or "System.Numerics.Vectors"))
            return false;
        if (comma < 0) return true;

        try { return string.Equals(new AssemblyName(name).Name, simpleName, StringComparison.Ordinal); }
        catch (ArgumentException) { return false; }
        catch (FileLoadException) { return false; }
    }

    internal static Assembly Resolve(string name)
    {
        if (_resolving || !ShouldRedirect(name)) return null;
        _resolving = true;
        try { return _netstandard ??= Assembly.Load("netstandard"); }
        catch (Exception) { return null; }
        finally { _resolving = false; }
    }
}

internal static class AssemblyVisibility
{
    internal static bool Apply(AssemblyDefinition assembly)
    {
        if (assembly.Name.Name != "Assembly-CSharp") return false;

        foreach (var type in assembly.MainModule.Types)
            if (type.Name != "<Module>") PublicizeType(type);

        return true;
    }

    private static void PublicizeType(TypeDefinition type)
    {
        if (type.IsNested)
            type.IsNestedPublic = true;
        else
            type.IsPublic = true;

        foreach (var method in type.Methods)
        {
            // Keep explicit interface mappings and runtime-controlled methods intact.
            // Ordinary property/event accessors are needed by shared code.
            if (method.IsPublic || method.HasOverrides || (method.IsRuntimeSpecialName && method.IsStatic)
                || (method.IsVirtual && method.Name == "Finalize" && !method.HasParameters))
                continue;

            method.IsPublic = true;
        }

        foreach (var field in type.Fields)
        {
            // Managed event subscribers bind to the accessor. Publishing its same-name
            // backing field makes both members visible to the C# compiler.
            if (field.IsPublic || type.Events.Any(e => e.Name == field.Name)) continue;
            if (!field.IsStatic && !field.IsLiteral && !HasSerializeAttr(field))
                field.IsNotSerialized = true;
            field.IsPublic = true;
        }

        if (type.FullName == "IslandSaveData")
        {
            var capacity = type.Fields.FirstOrDefault(f => f.Name == "MAX_BIOME_ISLANDS"
                && f.IsStatic && !f.IsLiteral && f.FieldType.MetadataType == MetadataType.Int32);
            // ExtensionIslandRuntime raises the same field that UpdateFileProps reads.
            // Keep the CLR from folding the initial capacity into the table builder.
            if (capacity != null) capacity.IsInitOnly = false;
        }

        foreach (var nested in type.NestedTypes)
            PublicizeType(nested);
    }

    private static bool HasSerializeAttr(FieldDefinition field)
    {
        foreach (var attribute in field.CustomAttributes)
        {
            if (attribute.AttributeType.FullName is "UnityEngine.SerializeField" or "UnityEngine.SerializeReference")
                return true;
        }
        return false;
    }
}
