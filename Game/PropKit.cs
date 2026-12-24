using System;
using Godot;

/// <summary>Small helpers shared by the props of the games, on top of <see cref="ModelBuilder"/>.</summary>
public static class PropKit
{
    /// <summary>One node with several parts below it, for models with something that moves.</summary>
    public static Node3D Root(string name, params Node3D[] parts)
    {
        var root = new Node3D { Name = name };
        foreach (var part in parts) root.AddChild(part);
        return root;
    }

    /// <summary>A round bar that bends smoothly through some points.</summary>
    public static void Curve(ModelBuilder b, Material paint, float radius, params Vector3[] points)
    {
        int steps = points.Length > 5 ? 2 : 4;
        var before = points[0];
        b.Add(SoftMesh.Ball(paint, radius, radius, radius, 8), before);
        for (int i = 1; i <= (points.Length - 1) * steps; i++)
        {
            var at = Along(points, i / (float)steps);
            b.Rod(paint, before, at, radius, 8);
            b.Add(SoftMesh.Ball(paint, radius, radius, radius, 8), at);
            before = at;
        }
    }

    /// <summary>A place on a smooth line through some points; t counts points.</summary>
    public static Vector3 Along(Vector3[] points, float t)
    {
        int i = Mathf.Clamp((int)t, 0, points.Length - 2);
        return points[i].CubicInterpolate(points[i + 1], points[Mathf.Max(i - 1, 0)], points[Mathf.Min(i + 2, points.Length - 1)], t - i);
    }

    /// <summary>The cross-section of a loft at some height, without its smoothing.</summary>
    public static Ring RingAt(Ring[] rings, float y)
    {
        int i = Mathf.Clamp(Array.FindLastIndex(rings, r => r.Y <= y), 0, rings.Length - 2);
        Ring a = rings[i], c = rings[i + 1];
        float t = (y - a.Y) / (c.Y - a.Y);
        return new(y, Mathf.Lerp(a.Rx, c.Rx, t), Mathf.Lerp(a.Rz, c.Rz, t), Mathf.Lerp(a.Cz, c.Cz, t));
    }

    public static float RadiusAt(Ring[] rings, float y) => RingAt(rings, y).Rx;

    /// <summary>The same cross-section a little larger, for a band around a loft.</summary>
    public static Ring Widen(Ring r, float by) => r with { Rx = r.Rx + by, Rz = r.Rz + by };
}
