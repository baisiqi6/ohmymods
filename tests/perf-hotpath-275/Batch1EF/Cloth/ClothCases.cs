using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingdomEnhancedMod;
using UnityEngine;

namespace Batch1EF;

public static class ClothCases
{
    public static void Run()
    {
        var vertices = new Il2CppStructArray<Vector3>(HeroArcherScarfGeometry.VertexCount);
        for (int i = 0; i < vertices.Length; i++) vertices[i] = new Vector3(i + 1, -3, 5);
        var mesh = new Mesh();
        var clear = typeof(HeroArcherCloth).GetMethod("ClearInvalidMesh", BindingFlags.Static | BindingFlags.NonPublic);
        bool valid = (bool)clear.Invoke(null, new object[] { mesh, vertices });
        if (valid || SpanStub<Vector3>.Calls != 1 || !ReferenceEquals(mesh.vertices, vertices))
            throw new InvalidOperationException("Invalid mesh must bulk-clear once and submit the same array");
        for (int i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            if (v.x != 0 || v.y != 0 || v.z != 0)
                throw new InvalidOperationException($"Stale coordinate at vertex {i}");
        }
    }
}
