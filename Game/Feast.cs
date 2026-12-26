using System;
using System.Collections.Generic;
using Godot;

/// <summary>
/// The great order is kept, and one sees it without reading: pennants unfurl over the works, the boilers whistle white steam, paper rains down, and whoever is about in the
/// street comes running. The pennants stay, as a sign that this level is won. For a single good rush there is a <see cref="Shower"/> of paper alone, at whom it was for.
/// </summary>
public sealed partial class Feast : Node3D
{
    /// <summary>A line of pennants from one point to another, that hangs through so far.</summary>
    public readonly record struct Line(Vector3 From, Vector3 To, float Sag);

    /// <summary>Seconds for which there is something going on.</summary>
    public const float Lasts = 45;
    private const float Unfurls = 2.6f;
    private static readonly Color[] Colours = { new(0.86f, 0.78f, 0.60f), new(0.50f, 0.075f, 0.050f), new(0.86f, 0.56f, 0.16f), new(0.075f, 0.27f, 0.20f) };

    private static Shader? _cloth, _paper;
    private readonly List<ShaderMaterial> _lines = new();
    private readonly List<(MultiMeshInstance3D Node, ShaderMaterial Paint, float Until)> _showers = new();
    private readonly List<Node3D> _poles = new();
    private readonly Random _luck = new(5);
    private Func<bool> _won = null!;
    private Func<IEnumerable<Vector3>> _whistles = null!;
    private SoftPuffs _puffs = null!;
    private Aabb _over;
    private float _out, _shown = -1, _since = float.MaxValue, _puffed, _time, _rained;

    /// <param name="won">Whether the pennants hang.</param>
    /// <param name="over">Where the paper comes down, from its upper face.</param>
    /// <param name="whistles">Where steam is blown off: over each boiler.</param>
    public static Feast Create(Func<bool> won, IEnumerable<Line> lines, Aabb over, SoftPuffs puffs, Func<IEnumerable<Vector3>> whistles)
    {
        var feast = new Feast { Name = "Feast", _won = won, _over = over, _puffs = puffs, _whistles = whistles, _out = won() ? 1 : 0 };
        foreach (var line in lines) feast.Hang(line);
        return feast;
    }

    /// <summary>What holds the pennants, at its place: it goes up with them, and until then nothing stands about empty.</summary>
    public void Pole(Node3D pole, Vector3 foot)
    {
        pole.Position = foot;
        _poles.Add(pole);
        AddChild(pole);
    }

    /// <summary>The moment itself.</summary>
    public void Cheer() => (_since, _rained) = (0, 0);

    /// <summary>Paper thrown up at a place, more of it the more it was worth.</summary>
    /// <param name="many">Pieces.</param>
    public void Shower(Vector3 at, int many) => Throw(many, 4.5f, _ => (at + new Vector3(Off(0.3f), 0, Off(0.3f)), new(Off(1.5f), 3.2f + 2.6f * _luck.NextSingle(), 0.8f + Off(1.2f)), 0.25f * _luck.NextSingle()));

    private float Off(float most) => most * (2 * _luck.NextSingle() - 1);

    public override void _Process(double delta)
    {
        float dt = Math.Min((float)delta, 0.1f);
        _time += dt;
        _out = Mathf.MoveToward(_out, _won() || _since < Lasts ? 1 : 0, dt / Unfurls);
        if (_out != _shown)
        {
            _shown = _out;
            foreach (var pole in _poles) (pole.Visible, pole.Scale) = (_out > 0, new(1, Mathf.Clamp(_out * 3, 0.01f, 1), 1)); // up first, then the pennants
            foreach (var line in _lines) line.SetShaderParameter("furled", 1 - _out);
        }
        foreach (var (_, paint, _) in _showers) paint.SetShaderParameter("now", _time);
        for (int i = _showers.Count - 1; i >= 0; i--)
            if (_showers[i].Until < _time)
            {
                _showers[i].Node.QueueFree();
                _showers.RemoveAt(i);
            }
        if (_since >= Lasts) return;
        _since += dt;
        // Three calls of the whistle, the last one long.
        if (_since is < 1.5f or > 2.1f and < 3.6f or > 4.2f and < 7.4f && _time - _puffed > 0.05f)
        {
            _puffed = _time;
            foreach (var at in _whistles()) _puffs.Add(at, new Color(0.96f, 0.95f, 0.92f, 0.75f), 0.95f, 4.6f, 1.9f);
        }
        // Paper in gusts, less and less.
        if (_since < 16 && _since > _rained)
        {
            _rained += 2;
            Throw(_since < 6 ? 150 : 80, 9, _ => (new(_over.Position.X + _over.Size.X * _luck.NextSingle(), _over.End.Y, _over.Position.Z + _over.Size.Z * _luck.NextSingle()), new(Off(0.8f), 0, Off(0.8f)), 2.2f * _luck.NextSingle()));
        }
    }

    // ---- pennants ----

    private void Hang(Line line)
    {
        const float apart = 0.52f, wide = 0.40f, high = 0.58f;
        float length = line.From.DistanceTo(line.To);
        int many = Math.Max(2, Mathf.RoundToInt(length / apart));
        Vector3 At(float t) => line.From.Lerp(line.To, t) + Vector3.Down * (line.Sag * 4 * t * (1 - t));
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        var along = (line.To - line.From) with { Y = 0 };
        var side = (along.LengthSquared() < 0.01f ? Vector3.Right : along).Normalized().Cross(Vector3.Up);
        // Colour: of the cloth; its alpha how far down a corner hangs. UV: where along the line it is, and a number of its own.
        void Corner(Vector3 at, Color c, float down, float share, float own)
        {
            tool.SetColor(new(c.SrgbToLinear(), down));
            tool.SetUV(new(share, own));
            tool.SetNormal(side);
            tool.AddVertex(at);
        }
        for (int i = 0; i < many; i++)
        {
            float t = (i + 0.5f) / many, half = wide / 2 / length;
            var (a, b, tip) = (At(t - half), At(t + half), At(t) + Vector3.Down * high);
            var colour = Colours[i % Colours.Length];
            Corner(a, colour, 0, t, i * 0.618f % 1);
            Corner(b, colour, 0, t, i * 0.618f % 1);
            Corner(tip, colour, 1, t, i * 0.618f % 1);
            // The cord above it, as a flat strip.
            Vector3 c0 = At((float)i / many), c1 = At((i + 1f) / many), up = Vector3.Up * 0.030f;
            foreach (var p in new[] { c0, c1, c1 + up, c0, c1 + up, c0 + up }) Corner(p, new(0.30f, 0.24f, 0.16f), 0, t, 0);
        }
        var paint = new ShaderMaterial { Shader = _cloth ??= new Shader { Code = Cloth } };
        paint.SetShaderParameter("high", high);
        paint.SetShaderParameter("side", side);
        paint.SetShaderParameter("furled", 1 - _out);
        _lines.Add(paint);
        var mesh = tool.Commit();
        mesh.SurfaceSetMaterial(0, paint);
        AddChild(new MeshInstance3D { Name = "Pennants", Mesh = mesh });
    }

    private const string Cloth = """
        shader_type spatial;
        render_mode cull_disabled, diffuse_lambert_wrap, specular_disabled;
        uniform float furled = 0.0;
        uniform float high = 0.5;
        uniform vec3 side = vec3(0.0, 0.0, 1.0);
        void vertex() {
            // They drop open one after the other along the line, and then move a little in the air.
            float open = smoothstep(0.0, 0.25, (1.0 - furled) * 1.25 - UV.x);
            float down = COLOR.a;
            VERTEX.y += down * high * (1.0 - open);
            VERTEX += side * down * 0.13 * open * (sin(TIME * 1.7 + UV.x * 14.0) + 0.5 * sin(TIME * 3.1 + UV.y * 20.0));
        }
        void fragment() {
            if (furled > 0.995) discard;
            ALBEDO = COLOR.rgb;
            ROUGHNESS = 0.9;
        }
        """;

    // ---- paper ----

    /// <summary>So many pieces, each with where it starts, how fast, and how much later than the first.</summary>
    private void Throw(int many, float seconds, Func<int, (Vector3 At, Vector3 Fast, float Late)> each)
    {
        var paint = new ShaderMaterial { Shader = _paper ??= new Shader { Code = Paper } };
        paint.SetShaderParameter("lasts", seconds);
        paint.SetShaderParameter("now", _time);
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, UseCustomData = true, Mesh = new QuadMesh { Size = new(0.13f, 0.085f), Material = paint }, InstanceCount = many };
        for (int i = 0; i < many; i++)
        {
            var (at, fast, late) = each(i);
            multi.SetInstanceTransform(i, new(Basis.Identity, at));
            var c = Colours[_luck.Next(Colours.Length)].Lightened(0.12f).SrgbToLinear();
            multi.SetInstanceColor(i, new(c, _luck.NextSingle()));
            multi.SetInstanceCustomData(i, new(fast.X, fast.Y, fast.Z, _time + late));
        }
        var node = new MultiMeshInstance3D { Name = "Paper", Multimesh = multi, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = new Aabb(-60, -30, -60, 160, 90, 160) };
        AddChild(node);
        IsoCamera.IgnoreHeight(node);
        _showers.Add((node, paint, _time + seconds + 2.5f));
    }

    private const string Paper = """
        shader_type spatial;
        render_mode cull_disabled, diffuse_lambert_wrap, specular_disabled;
        uniform float now;
        uniform float lasts = 8.0;
        void vertex() {
            float t = now - INSTANCE_CUSTOM.w, own = COLOR.a;
            float there = step(0.0, t) * smoothstep(0.0, 0.10, t) * (1.0 - smoothstep(lasts * 0.8, lasts, t));
            t = max(t, 0.0);
            // Light as it is, the air takes its speed within half a second, and then it sinks and flutters.
            float slow = (1.0 - exp(-2.2 * t)) / 2.2;
            vec3 at = INSTANCE_CUSTOM.xyz * slow;
            at.y -= (0.9 + 0.7 * own) * (t - slow);
            at.xz += vec2(sin(t * (1.6 + own) + own * 40.0), cos(t * (1.3 + own) + own * 70.0)) * 0.28 * min(t, 1.0) + vec2(-0.45, -0.1) * t * 0.6;
            float a = own * 40.0 + t * (3.0 + 4.0 * own), b = own * 90.0 + t * (2.0 + 3.0 * own);
            mat3 roll = mat3(vec3(cos(a), sin(a), 0.0), vec3(-sin(a), cos(a), 0.0), vec3(0.0, 0.0, 1.0)) * mat3(vec3(1.0, 0.0, 0.0), vec3(0.0, cos(b), sin(b)), vec3(0.0, -sin(b), cos(b)));
            VERTEX = roll * VERTEX * there + at;
            NORMAL = roll * NORMAL;
        }
        void fragment() {
            ALBEDO = COLOR.rgb;
            ROUGHNESS = 0.9;
        }
        """;
}
