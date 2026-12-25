using System;
using Godot;

/// <summary>Adds surfaces to meshes. The only place that calls <see cref="ArrayMesh.AddSurfaceFromArrays"/>.</summary>
public static class Surfaces
{
    // Left out, they are made anew by every call, and nothing keeps those alive during it either.
    private static readonly Godot.Collections.Array<Godot.Collections.Array> NoBlends = new();
    private static readonly Godot.Collections.Dictionary NoLods = new();

    /// <summary>
    /// Adds a surface of triangles; Godot copies what it is given. Its binding hands over no more than the address of an array:
    /// without <see cref="GC.KeepAlive"/> the garbage collector may free the array while Godot reads it, and the game crashes.
    /// </summary>
    public static void AddTriangles(this ArrayMesh mesh, Godot.Collections.Array arrays, Godot.Collections.Array<Godot.Collections.Array>? blends = null)
    {
        Finalizers.Settle();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, blends ?? NoBlends, NoLods);
        GC.KeepAlive(arrays);
        GC.KeepAlive(blends);
    }

    /// <summary>Puts one array of a surface in its place and lets go of what carried it there; see <see cref="Finalizers"/>.</summary>
    public static void Put(this Godot.Collections.Array arrays, Mesh.ArrayType what, Variant values)
    {
        using (values) arrays[(int)what] = values; // it takes a copy
    }

    /// <summary>Lets go of an array now. One of a certain type has no Dispose of its own.</summary>
    public static void Free<[MustBeVariant] T>(this Godot.Collections.Array<T> array) => ((Godot.Collections.Array)array).Dispose();
}
