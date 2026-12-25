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
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, blends ?? NoBlends, NoLods);
        GC.KeepAlive(arrays);
        GC.KeepAlive(blends);
    }
}
