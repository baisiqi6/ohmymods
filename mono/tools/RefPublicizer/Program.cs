using System;
using System.IO;
using Mono.Cecil;
using OhMyMods.PublicizerPatcher;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: RefPublicizer <input-dll> <output-dll>");
    return 1;
}

string inputDll = Path.GetFullPath(args[0]);
string outputDll = Path.GetFullPath(args[1]);
if (Path.GetFileName(inputDll) != "Assembly-CSharp.dll" ||
    string.Equals(inputDll, outputDll, StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("RefPublicizer requires Assembly-CSharp.dll and a separate output file.");
    return 1;
}

using var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(Path.GetDirectoryName(inputDll)!);
using var assembly = AssemblyDefinition.ReadAssembly(inputDll, new ReaderParameters { AssemblyResolver = resolver });
if (!AssemblyVisibility.Apply(assembly))
{
    Console.Error.WriteLine("RefPublicizer expected the Assembly-CSharp assembly.");
    return 1;
}

Directory.CreateDirectory(Path.GetDirectoryName(outputDll)!);
assembly.Write(outputDll);
Console.WriteLine($"Publicized {inputDll} -> {outputDll}");
return 0;
