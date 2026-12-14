using Mono.Cecil;
using System.Linq;
#if BEPINEX_PRELOADER
using BepInEx.Preloader.Core.Patching;
#endif

namespace OhMyMods.PublicizerPatcher;

#if BEPINEX_PRELOADER
[PatcherPluginInfo("com.ohmymods.publicizer", "OhMyMods Publicizer Patcher", "11.8.0")]
public sealed class PublicizerPatcher : BasePatcher
{
    [TargetAssembly("Assembly-CSharp.dll")]
    public bool Publicize(AssemblyDefinition assembly) => AssemblyVisibility.Apply(assembly);
}
#endif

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
