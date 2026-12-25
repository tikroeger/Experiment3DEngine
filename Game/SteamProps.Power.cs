using System;
using System.Collections.Generic;
using Godot;
using static SteamModel;

/// <summary>What carries the power of an engine to where it is used: belts, and shafts under the ceiling.</summary>
public static partial class SteamProps
{
    private static ImageTexture? _leather;

    /// <summary>Leather with a laced seam and a few darker lengths, so that one sees it run.</summary>
    private static ImageTexture Leather()
    {
        if (_leather != null) return _leather;
        const int wide = 32, high = 1024;
        using var image = Image.CreateEmpty(wide, high, true, Image.Format.Rgb8);
        for (int y = 0; y < high; y++)
        for (int x = 0; x < wide; x++)
        {
            float tone = 0.86f + 0.10f * Mathf.Sin(y * 0.05f) + 0.08f * ((x * 37 + y * 91) % 17 / 17f - 0.5f);
            if (x is < 2 or > wide - 3) tone *= 0.6f;
            int seam = y % (high / 2);
            // Two ends that overlap: a dark edge, and a row of pale stitches on each side of it.
            if (seam is 9 or 10) tone *= 0.35f;
            else if ((seam is >= 3 and <= 6 or >= 13 and <= 16) && x % 6 is 2 or 3) tone *= 1.9f;
            image.SetPixel(x, y, new Color(0.20f, 0.105f, 0.050f) * tone);
        }
        image.GenerateMipmaps();
        return _leather = ImageTexture.CreateFromImage(image);
    }

    /// <summary>
    /// A flat belt over two pulleys whose shafts lie along X. It runs with the first of them: show it the same <see cref="SteamSigns.Turn"/>.
    /// With "loose_belt" it flaps and lags behind.
    /// </summary>
    public static SteamModel Belt(Vector3 a, float radiusA, Vector3 b, float radiusB, float wide)
    {
        // In the plane of the pulleys: Z to the right, Y up. The belt leaves both where a common tangent touches them.
        Vector2 from = new(a.Z, a.Y), to = new(b.Z, b.Y);
        float gap = from.DistanceTo(to), way = (to - from).Angle(), open = Mathf.Acos((radiusA - radiusB) / gap);
        var path = new List<(Vector2 At, Vector2 Out, float Loose)>();
        const int round = 28, free = 14;
        void Arc(Vector2 middle, float radius, float first, float last)
        {
            for (int i = 0; i <= round; i++)
            {
                var o = Vector2.FromAngle(Mathf.Lerp(first, last, i / (float)round));
                path.Add((middle + o * (radius + 0.008f), o, 0));
            }
        }
        void Free()
        {
            var (start, o, _) = path[^1];
            var end = path.Count > round + 2 ? path[0].At : to + Vector2.FromAngle(way - open) * (radiusB + 0.008f);
            for (int i = 1; i < free; i++) path.Add((start.Lerp(end, i / (float)free), o, Mathf.Sin(Mathf.Pi * i / free)));
        }
        Arc(from, radiusA, way + open, way + Mathf.Tau - open);
        Free();
        Arc(to, radiusB, way - open, way + open);
        Free();
        path.Add(path[0]);

        float length = 0;
        var points = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();
        for (int i = 0; i < path.Count; i++)
        {
            if (i > 0) length += path[i].At.DistanceTo(path[i - 1].At);
            foreach (int s in new[] { -1, 1 })
            {
                points.Add(new(a.X + s * wide / 2, path[i].At.Y, path[i].At.X));
                normals.Add(new(0, path[i].Out.Y, path[i].Out.X));
                uvs.Add(new(s < 0 ? 0 : 1, length));
            }
            if (i > 0) indices.AddRange(new[] { 2 * i - 2, 2 * i - 1, 2 * i, 2 * i - 1, 2 * i + 1, 2 * i });
        }
        for (int i = 0; i < uvs.Count; i++) uvs[i] = new(uvs[i].X, uvs[i].Y / length);
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddTriangles(arrays);
        var paint = new StandardMaterial3D { AlbedoTexture = Leather(), Roughness = 0.55f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        mesh.SurfaceSetMaterial(0, paint);
        float all = length;
        return new SteamModel { Name = "Belt" }.With(new MeshInstance3D { Name = "Leather", Mesh = mesh }, (n, s, t) =>
        {
            // A turn about X carries +Z downwards, against the way the belt is listed.
            paint.Uv1Offset = new(0, Mathf.PosMod(-s.Turn * radiusA / all * (1 - 0.4f * s.Seen("loose_belt")), 1), 0);
            n.Position = new((0.03f * s.Seen("loose_belt") + 0.02f * s.Racing) * Mathf.Sin(t * 31), 0, 0);
        });
    }

    /// <summary>
    /// A shaft along X that hangs under a ceiling, with pulleys on it. It turns with the engine: <paramref name="ratio"/> times as fast, as the belt between
    /// them has it. The origin is the middle of the shaft.
    /// </summary>
    /// <param name="pulleys">Where along the shaft, how large and how wide.</param>
    /// <param name="hangs">Metres from the shaft up to the ceiling.</param>
    public static SteamModel LineShaft(float length, float ratio, float hangs, params (float X, float Radius, float Wide)[] pulleys)
    {
        var model = new SteamModel { Name = "LineShaft" };
        int hangers = Math.Max(2, Mathf.RoundToInt(length / 3.2f) + 1);
        model.With(Part("Hangers", b =>
        {
            for (int i = 0; i < hangers; i++)
            {
                float x = Mathf.Lerp(-length / 2 + 0.25f, length / 2 - 0.25f, i / (hangers - 1f));
                foreach (int s in new[] { -1, 1 }) b.Add(ModelKit.Box(Iron, new(0.09f, hangs * 1.03f, 0.06f), 0.015f), new(x, hangs / 2, s * 0.13f), new(s * 9, 0, 0));
                b.Add(ModelKit.Box(Iron, new(0.16f, 0.06f, 0.62f), 0.015f), new(x, hangs, 0));
                b.Add(ModelKit.Box(Iron, new(0.13f, 0.20f, 0.26f), 0.04f), new(x, 0, 0));
                b.Add(ModelKit.Disc(Brass, 0.085f, 0.18f, 0.012f, 18), new(x, 0, 0), AlongX);
                Oiler(b, new(x, 0.12f, 0));
            }
        }));
        model.With(Part("Shaft", b =>
        {
            b.Rod(Steel, new(-length / 2, 0, 0), new(length / 2, 0, 0), 0.05f, 16);
            foreach (var (x, radius, wide) in pulleys)
            {
                b.Add(Hoop(Iron, radius, radius * 0.88f, wide, 40), new(x, 0, 0), AlongX);
                b.Add(Hoop(Steel, radius + 0.004f, radius - 0.02f, wide * 0.8f, 40), new(x, 0, 0), AlongX);
                b.Add(ModelKit.Disc(Iron, 0.10f, wide * 1.1f, 0.012f, 18), new(x, 0, 0), AlongX);
                for (int i = 0; i < 5; i++) b.Rod(i == 0 ? Brass : Red, new(x, 0, 0), new Vector3(x, 0, 0) + Vector3.Up.Rotated(Vector3.Right, i * Mathf.Tau / 5) * radius * 0.9f, Mathf.Max(0.02f, radius * 0.06f), 8);
            }
        }), (n, s, _) => n.Rotation = new(s.Turn * ratio, 0, 0));
        return model;
    }
}
