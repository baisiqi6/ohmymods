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
        var handle = new HeroArcherCloth.Handle();
        handle.Meshes[0] = mesh;
        handle.Vertices[0] = vertices;
        handle.HasUploadedMesh[0] = true;
        var clear = typeof(HeroArcherCloth).GetMethod("ClearInvalidMesh", BindingFlags.Static | BindingFlags.NonPublic);
        int spans = SpanStub<Vector3>.Calls;
        bool valid = (bool)clear.Invoke(null, new object[] { handle, 0 });
        if (valid || handle.HasUploadedMesh[0] || SpanStub<Vector3>.Calls != spans + 1
            || !ReferenceEquals(mesh.vertices, vertices))
            throw new InvalidOperationException("Invalid mesh must bulk-clear once and submit the same array");
        for (int i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            if (v.x != 0 || v.y != 0 || v.z != 0)
                throw new InvalidOperationException($"Stale coordinate at vertex {i}");
        }
        UnchangedPixelsSkipUploads();
    }

    private static void UnchangedPixelsSkipUploads()
    {
        var actor = new GameObject();
        var reference = actor.AddComponent<SpriteRenderer>();
        var handle = HeroArcherCloth.Create(actor.transform, reference)
            ?? throw new InvalidOperationException("Missing cloth");
        var primary = handle.Meshes[0];
        var secondary = handle.Meshes[1];
        int vertexWrites = primary.VertexWrites, boundsWrites = primary.BoundsWrites;
        int secondaryWrites = secondary.VertexWrites, spans = SpanStub<Vector3>.Calls;
        HeroArcherCloth.Tick(handle, 0f, 0f, true);
        if (primary.VertexWrites != vertexWrites || primary.BoundsWrites != boundsWrites
            || secondary.VertexWrites != secondaryWrites || SpanStub<Vector3>.Calls != spans)
            throw new InvalidOperationException("Identical raster must not write either mesh or span");

        var points = handle.Chains[0].PointsX;
        float original = points[1];
        points[1] = float.NaN;
        HeroArcherCloth.Tick(handle, 0f, 0f, true);
        if (primary.VertexWrites != vertexWrites + 1 || handle.Renderers[0].enabled)
            throw new InvalidOperationException("Invalid geometry must clear the mesh and hide the cloth");
        points[1] = original;
        HeroArcherCloth.Tick(handle, 0f, 0f, true);
        if (primary.VertexWrites != vertexWrites + 2 || primary.BoundsWrites != boundsWrites + 1
            || secondary.VertexWrites != secondaryWrites || !handle.Renderers[0].enabled)
            throw new InvalidOperationException("Recovery must re-upload the original raster on just the invalidated chain");

        float originalCenterX = primary.bounds.center.x;
        for (int i = 0; i < points.Length; i++) points[i] += 1f / 32f;
        HeroArcherCloth.Tick(handle, 0f, 0f, true);
        if (primary.VertexWrites != vertexWrites + 3 || primary.BoundsWrites != boundsWrites + 2
            || primary.bounds.center.x != originalCenterX + 1f / 32f || secondary.VertexWrites != secondaryWrites)
            throw new InvalidOperationException("One pixel translation must upload exact bounds only for the changed chain");
        HeroArcherCloth.Destroy(handle);
    }
}
