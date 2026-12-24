using System;
using System.Collections.Generic;
using Godot;

/// <summary>One cross-section of a <see cref="SoftMesh.Loft"/>: an oval at height Y, optionally shifted forwards by Cz.</summary>
public readonly record struct Ring(float Y, float Rx, float Rz, float Cz = 0);

/// <summary>Small closed meshes with soft shapes, built from code.</summary>
public static class SoftMesh
{
    /// <summary>
    /// A closed skin over a stack of ovals, listed from bottom to top and rounded off between them.
    /// </summary>
    /// <param name="squareness">2 gives ovals; larger values give rounder-cornered boxes.</param>
    /// <param name="smoothing">Sections added between two rings; 1 keeps the outline exactly as listed.</param>
    /// <param name="shapes">Other outlines with the same number of rings, which the mesh can be blended towards (blend shapes 0, 1, ...).</param>
    public static ArrayMesh Loft(Material material, Ring[] rings, int sides = 14, float squareness = 2f, int smoothing = 3, params Ring[][] shapes)
    {
        int sections = (rings.Length - 1) * smoothing + 1, bottom = sections * sides, top = bottom + 1;
        var indices = new List<int>();
        int last = (sections - 1) * sides;
        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            for (int r = 0; r < last; r += sides)
            {
                indices.AddRange(new[] { r + i, r + next, r + sides + i });
                indices.AddRange(new[] { r + next, r + sides + next, r + sides + i });
            }
            indices.AddRange(new[] { bottom, next, i });
            indices.AddRange(new[] { top, last + i, last + next });
        }

        var mesh = new ArrayMesh { BlendShapeMode = Mesh.BlendShapeMode.Normalized }; // shapes are whole outlines, not offsets
        var blends = new Godot.Collections.Array<Godot.Collections.Array>();
        for (int i = 0; i < shapes.Length; i++)
        {
            mesh.AddBlendShape($"shape{i}");
            var blend = new Godot.Collections.Array();
            blend.Resize((int)Mesh.ArrayType.Max);
            Skin(blend, Smooth(shapes[i], smoothing), indices, sides, squareness);
            blends.Add(blend);
        }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        Skin(arrays, Smooth(rings, smoothing), indices, sides, squareness);
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, blends);
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    /// <summary>Corner points and normals of a loft: each section in turn, then the middle of the bottom and of the top.</summary>
    private static void Skin(Godot.Collections.Array arrays, List<Ring> sections, List<int> indices, int sides, float squareness)
    {
        var points = new List<Vector3>();
        foreach (var r in sections)
        for (int i = 0; i < sides; i++)
        {
            float angle = Mathf.Tau * i / sides, c = Mathf.Cos(angle), s = Mathf.Sin(angle);
            float x = Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 2 / squareness);
            float z = Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), 2 / squareness);
            points.Add(new Vector3(x * r.Rx, r.Y, z * r.Rz + r.Cz));
        }
        points.Add(new Vector3(0, sections[0].Y, sections[0].Cz));
        points.Add(new Vector3(0, sections[^1].Y, sections[^1].Cz));

        // Shared corners average the faces around them, which is what makes the shape look soft.
        var normals = new Vector3[points.Count];
        for (int t = 0; t < indices.Count; t += 3)
        {
            Vector3 a = points[indices[t]], b = points[indices[t + 1]], c = points[indices[t + 2]];
            var n = (c - a).Cross(b - a);
            for (int k = 0; k < 3; k++) normals[indices[t + k]] += n;
        }
        for (int i = 0; i < normals.Length; i++) normals[i] = normals[i].Normalized();
        arrays[(int)Mesh.ArrayType.Vertex] = points.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals;
    }

    /// <summary>An egg or ball around the origin.</summary>
    public static ArrayMesh Ball(Material material, float rx, float ry, float rz, int sides = 12)
    {
        const int steps = 8;
        var rings = new Ring[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            float angle = Mathf.Pi * i / steps, r = Mathf.Max(Mathf.Sin(angle), 0.02f);
            rings[i] = new Ring(-ry * Mathf.Cos(angle), rx * r, rz * r);
        }
        return Loft(material, rings, sides, smoothing: 1);
    }

    /// <summary>A limb hanging down from the origin with rounded ends, so that joints stay closed when bent.</summary>
    public static ArrayMesh Limb(Material material, float length, float topRadius, float bottomRadius, int sides = 10) =>
        Loft(material, new Ring[]
        {
            new(-length - bottomRadius, bottomRadius * 0.1f, bottomRadius * 0.1f),
            new(-length - bottomRadius * 0.7f, bottomRadius * 0.7f, bottomRadius * 0.7f),
            new(-length, bottomRadius, bottomRadius),
            new(0, topRadius, topRadius),
            new(topRadius * 0.7f, topRadius * 0.7f, topRadius * 0.7f),
            new(topRadius, topRadius * 0.1f, topRadius * 0.1f),
        }, sides, smoothing: 1);

    private static List<Ring> Smooth(Ring[] rings, int steps)
    {
        var result = new List<Ring>();
        for (int i = 0; i + 1 < rings.Length; i++)
        {
            Ring a = rings[Math.Max(i - 1, 0)], b = rings[i], c = rings[i + 1], d = rings[Math.Min(i + 2, rings.Length - 1)];
            for (int k = 0; k < steps; k++)
            {
                float t = k / (float)steps;
                float Curve(float p, float q, float r, float s) => Mathf.CubicInterpolate(q, r, p, s, t);
                result.Add(new Ring(
                    Mathf.Lerp(b.Y, c.Y, t),
                    Mathf.Max(Curve(a.Rx, b.Rx, c.Rx, d.Rx), 0.001f),
                    Mathf.Max(Curve(a.Rz, b.Rz, c.Rz, d.Rz), 0.001f),
                    Curve(a.Cz, b.Cz, c.Cz, d.Cz)));
            }
        }
        result.Add(rings[^1]);
        return result;
    }
}
