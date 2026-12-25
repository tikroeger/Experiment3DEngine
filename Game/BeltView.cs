using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// Draws the belts of a world and what lies on them. Belts are rebuilt when one is laid or taken away (<see cref="BeltSim.Revision"/>); the goods are placed
/// anew in every frame, between where they were at the last step of the world and where they are now, so that they glide although the world steps ten times a second.
/// </summary>
public sealed partial class BeltView : Node3D
{
    /// <summary>Height of the belt above the floor of its cell.</summary>
    public const float Top = 0.44f;
    private const float Wide = 0.80f;

    private const string FlowShader = """
        shader_type spatial;
        uniform float run = 0.0;
        void fragment() {
            // Chevrons that wander along V, one for each quarter of a metre.
            float v = UV.y * 2.0 - run * 4.0 + abs(UV.x - 0.5) * 0.9;
            float line = smoothstep(0.30, 0.36, fract(v)) * (1.0 - smoothstep(0.56, 0.62, fract(v)));
            ALBEDO = mix(vec3(0.045, 0.045, 0.055), vec3(0.55, 0.42, 0.07), line * 0.8);
            ROUGHNESS = 0.85;
        }
        """;
    private static Shader? _code;

    private sealed class Heap
    {
        public required MultiMesh Mesh;
        public int Count;
    }

    private Simulation _sim = null!;
    private Func<string, Mesh> _meshOf = null!;
    private readonly ShaderMaterial _flow = new();
    private readonly Dictionary<string, MultiMeshInstance3D> _shapes = new();
    private readonly Dictionary<string, List<Transform3D>> _places = new();
    private readonly Dictionary<string, Heap> _heaps = new();
    private readonly Dictionary<Int3, (Vector3 In, Vector3 Out)> _sides = new();
    private readonly List<BeltItem> _items = new();
    private readonly List<(Int3 Cell, Vector3 At)> _middles = new();
    private int _revision = -1;
    private float _run;

    /// <summary>How fast the simulation goes compared with the clock: 0 while it is paused.</summary>
    public float Pace { get; set; } = 1;
    /// <summary>How far the picture is between the last two steps of the world, 0 to 1.</summary>
    public float Between { get; set; } = 1;
    public int ItemCount => _items.Count;

    /// <param name="meshOf">What a piece of some goods looks like, standing on the origin.</param>
    public static BeltView Create(Simulation sim, Func<string, Mesh> meshOf)
    {
        var view = new BeltView { Name = "Belts", _sim = sim, _meshOf = meshOf };
        view._flow.Shader = _code ??= new Shader { Code = FlowShader };
        view.Shape("strip", b => Strip(b, 1));
        view.Shape("tile", b => b.Add(ModelKit.Box(b.Paint(Metal, 0.5f), new(Wide + 0.08f, 0.07f, Wide + 0.08f), 0.02f), new(0, -0.04f, 0)));
        view.Shape("rail", b => b.Add(ModelKit.Box(b.Paint(Yellow, 0.5f), new(Wide + 0.10f, 0.13f, 0.05f), 0.015f), default));
        view.Shape("leg", b =>
        {
            foreach (float x in new[] { -0.30f, 0.30f }) b.Add(ModelKit.Box(b.Paint(Metal, 0.5f), new(0.07f, Top - 0.06f, 0.07f), 0.015f), new(x, (Top - 0.06f) / 2, 0));
            b.Add(ModelKit.Box(b.Paint(Metal, 0.5f), new(0.62f, 0.05f, 0.06f), 0.01f), new(0, 0.12f, 0));
        });
        var plane = new PlaneMesh { Size = new(0.62f, 1), Material = view._flow };
        view.Shape("flow", plane);
        return view;
    }

    private static readonly Color Metal = new(0.26f, 0.28f, 0.31f), Yellow = new(0.88f, 0.62f, 0.12f);

    /// <summary>A metre of belt along Z with a rail on both sides, its surface at height 0. Also for the preview of the building cursor.</summary>
    public static void Strip(ModelBuilder b, float length)
    {
        b.Add(ModelKit.Box(b.Paint(Metal, 0.5f), new(Wide, 0.07f, length), 0.01f), new(0, -0.04f, 0));
        foreach (float x in new[] { -1f, 1f }) b.Add(ModelKit.Box(b.Paint(Yellow, 0.5f), new(0.05f, 0.13f, length), 0.01f), new(x * (Wide / 2 + 0.02f), 0, 0));
    }

    private void Shape(string name, Action<ModelBuilder> make)
    {
        var b = new ModelBuilder();
        make(b);
        var node = b.Build(name);
        Shape(name, node.Mesh);
        node.Free();
    }

    private void Shape(string name, Mesh mesh)
    {
        var node = new MultiMeshInstance3D { Name = name, Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh } };
        AddChild(node);
        _shapes[name] = node;
        _places[name] = new();
    }

    public override void _Process(double delta)
    {
        var belts = _sim.Belts;
        if (belts.Revision != _revision)
        {
            _revision = belts.Revision;
            Build();
        }
        _run = (_run + (float)delta * Pace) % 1000;
        _flow.SetShaderParameter("run", _run);
        PlaceItems();
    }

    private static Vector3 V(Int3 c) => new(c.X, c.Y, c.Z);
    private static Vector3 Middle(Int3 c) => new(c.X + 0.5f, c.Y + Top, c.Z + 0.5f);

    /// <summary>Where a piece hands on to, whether or not something is there.</summary>
    private static Int3 OutOf(BeltPiece p) => p.Way switch
    {
        BeltWay.Up => p.Cell + Turning.Ahead(p.Rotation) + Int3.Up, BeltWay.Down => p.Cell + Turning.Ahead(p.Rotation) + Int3.Down,
        BeltWay.Lift => p.Cell + Int3.Up, BeltWay.Drop => p.Cell + Int3.Down, _ => p.Cell + Turning.Ahead(p.Rotation),
    };

    private void Build()
    {
        foreach (var list in _places.Values) list.Clear();
        _sides.Clear();
        _middles.Clear();
        var pieces = _sim.Belts.Pieces;
        var at = pieces.ToDictionary(p => p.Cell);
        var outs = pieces.ToDictionary(p => p.Cell, p =>
        {
            var list = new List<Int3> { OutOf(p) };
            if (p.Splits)
                foreach (int turn in new[] { 1, 3 })
                    if (p.Cell + Turning.Ahead(p.Rotation + turn) is var side && at.TryGetValue(side, out var next) && OutOf(next) != p.Cell) list.Add(side);
            return list;
        });
        var feeders = new Dictionary<Int3, List<Int3>>();
        foreach (var (cell, to) in outs)
            foreach (var c in to)
                if (at.ContainsKey(c) && !outs[c].Contains(cell)) (feeders.TryGetValue(c, out var list) ? list : feeders[c] = new()).Add(cell);

        foreach (var p in pieces)
        {
            var middle = Middle(p.Cell);
            _middles.Add((p.Cell, middle));
            var ahead = V(Turning.Ahead(p.Rotation));
            var ins = feeders.TryGetValue(p.Cell, out var from) ? from.Select(f => V(f - p.Cell)).ToList() : new() { -ahead };
            var gives = outs[p.Cell].Select(o => V(o - p.Cell)).ToList();
            _sides[p.Cell] = (ins[0], gives[0]);
            foreach (var i in ins) Flow(middle + i / 2, middle);
            foreach (var o in gives) Flow(middle, middle + o / 2);
            bool flat = ins.Concat(gives).All(v => v.Y == 0);
            bool straight = flat && ins.Count == 1 && gives.Count == 1 && ins[0].IsEqualApprox(-gives[0]);
            if (straight || !flat)
            {
                foreach (var i in ins) Bed(middle + i / 2, middle);
                foreach (var o in gives) Bed(middle, middle + o / 2);
            }
            else
            {
                _places["tile"].Add(new(Basis.Identity, middle));
                for (int r = 0; r < 4; r++)
                {
                    var way = V(Turning.Ahead(r));
                    bool open = ins.Concat(gives).Any(v => v.IsEqualApprox(way));
                    if (open) Bed(middle + way * 0.42f, middle + way * 0.5f);
                    else _places["rail"].Add(new(new Basis(Vector3.Up, r % 2 * Mathf.Pi / 2), middle + way * 0.42f));
                }
            }
            if (_sim.World.IsFullSolid(p.Cell + Int3.Down)) _places["leg"].Add(new(new Basis(Vector3.Up, p.Rotation * Mathf.Pi / 2), middle - new Vector3(0, Top, 0)));
        }
        foreach (var (name, node) in _shapes)
        {
            var list = _places[name];
            node.Multimesh.InstanceCount = list.Count;
            for (int i = 0; i < list.Count; i++) node.Multimesh.SetInstanceTransform(i, list[i]);
        }

        void Bed(Vector3 a, Vector3 b) => _places["strip"].Add(Along(a, b, 0));
        // The chevrons run towards +V, which is +Z of the plane.
        void Flow(Vector3 a, Vector3 b) => _places["flow"].Add(Along(a, b, 0.006f));
    }

    /// <summary>Puts a metre along Z between two places; upright ones face the camera's usual side.</summary>
    public static Transform3D Along(Vector3 a, Vector3 b, float above)
    {
        var way = b - a;
        float length = way.Length();
        var z = way / length;
        var side = Mathf.Abs(z.Y) > 0.99f ? Vector3.Right : Vector3.Up.Cross(z).Normalized();
        var up = z.Cross(side);
        return new(new Basis(side, up, z * length), (a + b) / 2 + up * above);
    }

    private void PlaceItems()
    {
        _items.Clear();
        _sim.Belts.AllItems(_items);
        foreach (var heap in _heaps.Values) heap.Count = 0;
        // Counted first: a larger buffer starts out empty.
        foreach (var item in _items)
        {
            if (!_heaps.TryGetValue(item.Good.Name, out var heap))
            {
                var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = _meshOf(item.Good.Name) };
                AddChild(new MultiMeshInstance3D { Name = $"Goods_{item.Good.Name}", Multimesh = multi });
                _heaps[item.Good.Name] = heap = new Heap { Mesh = multi };
            }
            heap.Count++;
        }
        foreach (var heap in _heaps.Values)
        {
            if (heap.Count > heap.Mesh.InstanceCount) heap.Mesh.InstanceCount = Math.Max(16, heap.Count * 2);
            heap.Mesh.VisibleInstanceCount = heap.Count;
            heap.Count = 0;
        }
        foreach (var item in _items)
        {
            var heap = _heaps[item.Good.Name];
            heap.Mesh.SetInstanceTransform(heap.Count++, PlaceOf(item));
        }
    }

    private Transform3D PlaceOf(BeltItem item)
    {
        var (into, outOf) = _sides.GetValueOrDefault(item.Cell);
        float offset = item.Offset - item.Moved * (1 - Between);
        var side = item.Side == default ? default : V(item.Side);
        Vector3 at = Middle(item.Cell), way;
        if (offset >= 500)
        {
            way = side == default ? outOf : side;
            at += way * (offset - 500) / 1000f;
        }
        else
        {
            var back = item.Offset < 500 && side != default ? side : into;
            at += back * (500 - offset) / 1000f;
            way = -back;
        }
        float yaw = Mathf.Abs(way.X) + Mathf.Abs(way.Z) < 0.01f ? 0 : Mathf.Atan2(way.X, way.Z);
        return new(new Basis(Vector3.Up, yaw).Scaled(Vector3.One * 0.92f), at + Vector3.Up * 0.012f);
    }

    /// <summary>The piece a ray meets first, no farther than <paramref name="reach"/>.</summary>
    public Int3? Pick(Vector3 from, Vector3 along, float reach, out float distance)
    {
        Int3? best = null;
        distance = reach;
        foreach (var (cell, at) in _middles)
        {
            if (Mathf.Abs(along.Y) < 0.001f) continue;
            float far = (at.Y - from.Y) / along.Y;
            var hit = from + along * far - at;
            if (far > 0 && far < distance && Mathf.Abs(hit.X) < 0.48f && Mathf.Abs(hit.Z) < 0.48f) (best, distance) = (cell, far);
        }
        return best;
    }
}
