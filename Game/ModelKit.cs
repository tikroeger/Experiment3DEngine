using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// Puts a model together from many parts and merges them into a single mesh with one surface
/// per material, so that a detailed prop costs a handful of draw calls. Parts that should move
/// on their own need a builder of their own.
/// </summary>
public sealed class ModelBuilder
{
    private sealed class Surface
    {
        public readonly List<Vector3> Points = new(), Normals = new();
        public readonly List<int> Indices = new();
    }

    private readonly Dictionary<Material, Surface> _surfaces = new();
    private readonly Dictionary<(Color, float, float), StandardMaterial3D> _paints = new();

    /// <summary>A plain coloured material. Asking again for the same one gives the same material, so its parts merge.</summary>
    /// <param name="glow">Light it gives off by itself: 0 none, 1 about as bright as in daylight.</param>
    public StandardMaterial3D Paint(Color color, float roughness = 0.6f, float glow = 0)
    {
        if (_paints.TryGetValue((color, roughness, glow), out var paint)) return paint;
        paint = new StandardMaterial3D
        {
            AlbedoColor = color, Roughness = roughness,
            EmissionEnabled = glow > 0, Emission = color, EmissionEnergyMultiplier = glow,
        };
        if (color.A < 1) paint.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
        return _paints[(color, roughness, glow)] = paint;
    }

    /// <summary>Adds a mesh; every surface of it needs a material.</summary>
    public void Add(Mesh mesh, Vector3 at = default, Vector3 degrees = default) =>
        Place(mesh, new Transform3D(Basis.FromEuler(degrees * (Mathf.Pi / 180)), at));

    public void Place(Mesh mesh, Transform3D place)
    {
        var turn = place.Basis.Inverse().Transposed();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            var material = mesh.SurfaceGetMaterial(s) ?? throw new ArgumentException("A part needs a material", nameof(mesh));
            if (!_surfaces.TryGetValue(material, out var surface)) _surfaces[material] = surface = new Surface();
            Finalizers.Settle();
            using var arrays = mesh.SurfaceGetArrays(s);
            using var points = arrays[(int)Mesh.ArrayType.Vertex];
            using var normals = arrays[(int)Mesh.ArrayType.Normal];
            using var indices = arrays[(int)Mesh.ArrayType.Index];
            int first = surface.Points.Count;
            foreach (var p in points.AsVector3Array()) surface.Points.Add(place * p);
            foreach (var n in normals.AsVector3Array()) surface.Normals.Add((turn * n).Normalized());
            foreach (int i in indices.AsInt32Array()) surface.Indices.Add(first + i);
        }
    }

    /// <summary>A round bar between two points.</summary>
    public void Rod(Material material, Vector3 from, Vector3 to, float radius, int sides = 8)
    {
        var along = to - from;
        var turn = new Basis(new Quaternion(Vector3.Up, along.Normalized()));
        Place(ModelKit.Disc(material, radius, along.Length(), radius * 0.3f, sides), new Transform3D(turn, (from + to) / 2));
    }

    /// <summary>Everything added so far as one node.</summary>
    public MeshInstance3D Build(string name)
    {
        var mesh = new ArrayMesh();
        foreach (var (material, surface) in _surfaces)
        {
            using var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays.Put(Mesh.ArrayType.Vertex, surface.Points.ToArray());
            arrays.Put(Mesh.ArrayType.Normal, surface.Normals.ToArray());
            arrays.Put(Mesh.ArrayType.Index, surface.Indices.ToArray());
            mesh.AddTriangles(arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
        return new MeshInstance3D { Name = name, Mesh = mesh };
    }
}

/// <summary>Simple solids with rounded edges, for machines, vehicles and furniture. Softer shapes: <see cref="SoftMesh"/>.</summary>
public static class ModelKit
{
    private const int CornerSteps = 4, EdgeSteps = 3;

    /// <summary>A box around the origin with rounded edges.</summary>
    /// <param name="corner">Radius of the four upright edges.</param>
    /// <param name="edge">Radius of the edges around the top and bottom; the same as the corners if not given.</param>
    /// <param name="taper">Width and depth of the top compared to the bottom.</param>
    public static ArrayMesh Box(Material material, Vector3 size, float corner = 0.03f, float? edge = null, float taper = 1)
    {
        corner = Mathf.Min(corner, Mathf.Min(size.X, size.Z) / 2);
        var outline = new List<(Vector2 Middle, Vector2 Out)>();
        for (int c = 0; c < 4; c++)
        {
            var middle = new Vector2(size.X / 2 - corner, size.Z / 2 - corner) * new Vector2(c is 0 or 3 ? 1 : -1, c < 2 ? 1 : -1);
            for (int i = 0; i <= CornerSteps; i++) outline.Add((middle, Vector2.FromAngle(Mathf.Pi / 2 * (c + i / (float)CornerSteps))));
        }
        return Upright(material, outline, corner, size.Y, Mathf.Min(edge ?? corner, corner), taper);
    }

    /// <summary>A cylinder around the origin with rounded edges, standing upright: a rod, a wheel, a button.</summary>
    public static ArrayMesh Disc(Material material, float radius, float height, float edge = 0.01f, int sides = 20)
    {
        var outline = new List<(Vector2, Vector2)>();
        for (int i = 0; i < sides; i++) outline.Add((Vector2.Zero, Vector2.FromAngle(Mathf.Tau * i / sides)));
        return Upright(material, outline, radius, height, Mathf.Min(edge, radius), 1);
    }

    /// <summary>A ring lying flat around the origin.</summary>
    /// <param name="radius">From the middle to the middle of the ring's own thickness.</param>
    public static TorusMesh Ring(Material material, float radius, float thickness) => new()
    {
        InnerRadius = radius - thickness / 2, OuterRadius = radius + thickness / 2, Rings = 20, RingSegments = 8, Material = material,
    };

    /// <summary>
    /// A shape turned on a lathe around the upright axis, with sharp edges: rims, pulleys, covers, columns, lamp shades. The outline is listed
    /// as (radius, height), upwards on the outside; coming back down on the inside makes it hollow.
    /// </summary>
    /// <param name="soft">Neighbouring pieces of the outline that meet at less than this many degrees are shaded as one curve.</param>
    public static ArrayMesh Turned(Material material, int sides, float soft, params (float R, float Y)[] outline)
    {
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var indices = new List<int>();
        Vector2 Out(int i)
        {
            if (i < 0 || i > outline.Length - 2) return Vector2.Zero;
            var way = new Vector2(outline[i + 1].R - outline[i].R, outline[i + 1].Y - outline[i].Y).Normalized();
            return new Vector2(way.Y, -way.X);
        }
        float close = Mathf.Cos(Mathf.DegToRad(soft));
        for (int s = 0; s + 1 < outline.Length; s++)
        {
            var own = Out(s);
            if (own == Vector2.Zero) continue;
            for (int end = 0; end < 2; end++)
            {
                var other = Out(end == 0 ? s - 1 : s + 1);
                var n = soft > 0 && own.Dot(other) > close ? (own + other).Normalized() : own;
                var (r, y) = outline[s + end];
                for (int i = 0; i <= sides; i++)
                {
                    var way = Vector2.FromAngle(Mathf.Tau * i / sides);
                    points.Add(new(way.X * r, y, way.Y * r));
                    normals.Add(new(way.X * n.X, n.Y, way.Y * n.X));
                }
            }
            int first = points.Count - 2 * (sides + 1), above = first + sides + 1;
            for (int i = 0; i < sides; i++) indices.AddRange(new[] { first + i, first + i + 1, above + i, first + i + 1, above + i + 1, above + i });
        }
        return Triangles(material, points, normals, indices);
    }

    /// <summary>Raised letters, readable from +Z and centred on the origin.</summary>
    /// <param name="height">Rough height of a capital letter in metres.</param>
    public static TextMesh Text(Material material, string text, float height) => new()
    {
        Text = text, FontSize = 48, PixelSize = height / 35, Depth = 0.03f, CurveStep = 2, Material = material,
    };

    /// <summary>A solid with the same outline at every height, except where the top and bottom edges are rounded off.</summary>
    private static ArrayMesh Upright(Material material, List<(Vector2 Middle, Vector2 Out)> outline, float radius, float height, float edge, float taper)
    {
        edge = Mathf.Min(edge, height / 2);
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        void Section(float y, float inset, float outwards, float up)
        {
            float scale = Mathf.Lerp(1, taper, y / height + 0.5f);
            foreach (var (middle, direction) in outline)
            {
                var p = (middle + direction * (radius - inset)) * scale;
                points.Add(new Vector3(p.X, y, p.Y));
                normals.Add(new Vector3(direction.X * outwards, up, direction.Y * outwards));
            }
        }
        for (int side = -1; side <= 1; side += 2)
        for (int i = 0; i <= EdgeSteps; i++)
        {
            float angle = Mathf.Pi / 2 * (side < 0 ? EdgeSteps - i : i) / EdgeSteps, c = Mathf.Cos(angle), s = Mathf.Sin(angle);
            Section(side * (height / 2 - edge + edge * s), edge * (1 - c), c, side * s);
        }

        int n = outline.Count, sections = points.Count / n, last = (sections - 1) * n;
        var indices = new List<int>();
        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n;
            for (int r = 0; r < last; r += n)
            {
                indices.AddRange(new[] { r + i, r + next, r + n + i });
                indices.AddRange(new[] { r + next, r + n + next, r + n + i });
            }
            if (i == 0 || next == 0) continue;
            indices.AddRange(new[] { 0, next, i });
            indices.AddRange(new[] { last, last + i, last + next });
        }

        return Triangles(material, points, normals, indices);
    }

    private static ArrayMesh Triangles(Material material, List<Vector3> points, List<Vector3> normals, List<int> indices)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays.Put(Mesh.ArrayType.Vertex, points.ToArray());
        arrays.Put(Mesh.ArrayType.Normal, normals.ToArray());
        arrays.Put(Mesh.ArrayType.Index, indices.ToArray());
        var mesh = new ArrayMesh();
        mesh.AddTriangles(arrays);
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }
}
