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
            if (x is < 3 or > wide - 4) tone *= 1.45f; // the cut edges are pale, by them one sees a belt before a dark floor
            int seam = y % (high / 2);
            // Two ends that overlap: a dark edge, and a row of pale stitches on each side of it.
            if (seam is 9 or 10) tone *= 0.35f;
            else if ((seam is >= 3 and <= 6 or >= 13 and <= 16) && x % 6 is 2 or 3) tone *= 1.9f;
            image.SetPixel(x, y, new Color(0.58f, 0.39f, 0.23f) * tone);
        }
        image.GenerateMipmaps();
        return _leather = ImageTexture.CreateFromImage(image);
    }

    /// <summary>
    /// A flat belt over two pulleys whose shafts lie along X. It runs with the first of them: show it the same <see cref="SteamSigns.Turn"/>.
    /// With "slipping_belt" it is slack and flaps, and it shudders while it "slips".
    /// </summary>
    /// <param name="until">Beyond this Z nothing of it is drawn: for one that goes out through a wall.</param>
    /// <param name="turn">The angle of the first pulley, if that is not <see cref="SteamSigns.Turn"/>.</param>
    public static SteamModel Belt(Vector3 a, float radiusA, Vector3 b, float radiusB, float wide, float until = -1000, Func<SteamSigns, float>? turn = null)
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
        var free2 = new List<Vector2>();
        var indices = new List<int>();
        for (int i = 0; i < path.Count; i++)
        {
            if (i > 0) length += path[i].At.DistanceTo(path[i - 1].At);
            foreach (int s in new[] { -1, 1 })
            {
                points.Add(new(a.X + s * wide / 2, path[i].At.Y, path[i].At.X));
                normals.Add(new(0, path[i].Out.Y, path[i].Out.X));
                uvs.Add(new(s < 0 ? 0 : 1, length));
                free2.Add(new(path[i].Loose, length));
            }
            if (i > 0) indices.AddRange(new[] { 2 * i - 2, 2 * i - 1, 2 * i, 2 * i - 1, 2 * i + 1, 2 * i });
        }
        for (int i = 0; i < uvs.Count; i++) uvs[i] = new(uvs[i].X, uvs[i].Y / length);
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV2] = free2.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddTriangles(arrays);
        var paint = new ShaderMaterial { Shader = _beltCode ??= new Shader { Code = BeltShader } };
        paint.SetShaderParameter("leather", Leather());
        paint.SetShaderParameter("until", until);
        mesh.SurfaceSetMaterial(0, paint);
        float all = length, ran = 0, was = 0;
        return new SteamModel { Name = "Belt" }.With(new MeshInstance3D { Name = "Leather", Mesh = mesh, ExtraCullMargin = 0.3f }, (n, s, t) =>
        {
            // A turn about X carries +Z downwards, against the way the belt is listed. An angle starts anew with each turn, the belt does not.
            float now = turn?.Invoke(s) ?? s.Turn;
            ran = Mathf.PosMod(ran - Mathf.Wrap(now - was, -Mathf.Pi, Mathf.Pi) * radiusA / all, 1);
            was = now;
            paint.SetShaderParameter("run", ran);
            paint.SetShaderParameter("clock", t % 1000);
            paint.SetShaderParameter("slack", 0.14f * s.Seen("slipping_belt") + 0.05f * Mathf.Clamp(s["slips"] * 2, 0, 1));
            paint.SetShaderParameter("ripple", 0.075f * s.Racing);
        });
    }

    private static Shader? _beltCode;

    /// <summary>Between the pulleys a slack belt swings slowly as a whole; one that runs too fast ripples in short quick waves. UV2 is how free it is there, and metres along it.</summary>
    private const string BeltShader = """
        shader_type spatial;
        render_mode cull_disabled;
        uniform sampler2D leather : source_color, repeat_enable, filter_linear_mipmap_anisotropic;
        uniform float run = 0.0;
        uniform float until = -1000.0;
        varying float along;
        uniform float clock = 0.0;
        uniform float slack = 0.0;
        uniform float ripple = 0.0;
        void vertex() {
            along = VERTEX.z;
            VERTEX += NORMAL * UV2.x * (slack * sin(clock * 7.0) + ripple * sin(UV2.y * 5.5 - clock * 34.0));
        }
        void fragment() {
            if (along < until) discard;
            ALBEDO = texture(leather, UV + vec2(0.0, run)).rgb;
            EMISSION = ALBEDO * 0.16;
            ROUGHNESS = 0.7;
        }
        """;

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
