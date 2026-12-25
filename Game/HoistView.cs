using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// Draws what hoists hang on (<see cref="HoistSim"/>): the ropes, the wheels, the counterweight, the drum on the shaft and a plain frame that holds
/// it all. The movers themselves are drawn by <see cref="MoverView"/>. Everything follows <see cref="Mover.Position"/>, so nothing has to be told to it,
/// not even after a load. A plain look to begin with: a game with a style of its own replaces it.
/// <c>AddChild(HoistView.Create(sim, worldView))</c>.
/// </summary>
public sealed partial class HoistView : Node3D
{
    private const float WheelRadius = 0.34f, DrumRadius = 0.26f, RopeRadius = 0.022f, WeightWide = 0.45f;

    /// <summary>One wheel and what hangs from it.</summary>
    private sealed class Fall
    {
        public required Node3D Wheel;
        /// <summary>Where the rope leaves the wheel, going down.</summary>
        public Vector3 Off;
        public required MeshInstance3D Rope;
        public readonly List<MeshInstance3D> Slings = new();
        public Node3D? Weight;
        /// <summary>Of the weight: from its middle to where the rope is tied.</summary>
        public float Tied;
    }

    private sealed class Rig
    {
        public required Node3D Root;
        public Vector3 Axis, Drum;
        public Node3D? DrumNode, Shoe;
        public MeshInstance3D? ToDrum;
        public readonly List<Fall> Falls = new();
        public double Height = double.NaN;
        public Int3 Cell;
    }

    private Simulation _sim = null!;
    private WorldView? _view;
    private readonly Dictionary<Hoist, Rig> _rigs = new();
    private readonly List<Hoist> _gone = new();
    private Mesh _rope = null!, _wheel = null!, _drum = null!;

    /// <summary>Is this one to be seen? For fog of war. Null shows all. One whose wheel is cut away with the building around it is never shown.</summary>
    public Func<Hoist, bool>? Shows { get; set; }
    /// <summary>
    /// Where a counterweight without a mover hangs, level with the middle of the mover and seen from there. Null, as from the start: just beyond the edge
    /// with the higher Z. Asked once for each hoist.
    /// </summary>
    public Func<Hoist, Vector3>? Beside { get; set; }
    /// <summary>So far above the topmost deck the ropes come together, and one gets on beneath. Set it before the first picture.</summary>
    public float Headroom { get; set; } = 2.3f;
    /// <summary>Two posts and a beam that hold the wheels; without them, for wheels under a ceiling. Set it before the first picture.</summary>
    public bool Frame { get; set; } = true;

    public static HoistView Create(Simulation sim, WorldView? view = null)
    {
        // After the movers' view, before the things.
        var hoists = new HoistView { Name = "Hoists", _sim = sim, _view = view, ProcessPriority = 6 };
        hoists._rope = Made(b => b.Add(ModelKit.Disc(b.Paint(new Color(0.62f, 0.50f, 0.32f), 0.9f), RopeRadius, 1, 0.001f, 6)));
        hoists._wheel = Made(b =>
        {
            var iron = b.Paint(Iron, 0.45f);
            b.Add(ModelKit.Ring(iron, WheelRadius, 0.09f), default, new(0, 0, 90));
            for (int i = 0; i < 3; i++) b.Add(ModelKit.Box(iron, new(0.05f, WheelRadius * 2, 0.05f), 0.01f), default, new(i * 60, 0, 0));
            b.Add(ModelKit.Disc(iron, 0.07f, 0.24f), default, new(0, 0, 90));
        });
        hoists._drum = Made(b =>
        {
            b.Add(ModelKit.Disc(b.Paint(new Color(0.52f, 0.40f, 0.24f), 0.9f), DrumRadius, 0.6f), default, new(0, 0, 90));
            foreach (float x in new[] { -0.32f, 0.32f }) b.Add(ModelKit.Disc(b.Paint(Iron, 0.45f), DrumRadius + 0.10f, 0.05f), new(x, 0, 0), new(0, 0, 90));
            // So that one sees it turn.
            foreach (float x in new[] { -0.355f, 0.355f }) b.Add(ModelKit.Box(b.Paint(Red, 0.5f), new(0.02f, DrumRadius * 1.8f, 0.07f), 0.005f), new(x, 0, 0));
        });
        return hoists;
    }

    private static readonly Color Iron = new(0.25f, 0.27f, 0.30f), Red = new(0.78f, 0.16f, 0.11f), Beam = new(0.44f, 0.31f, 0.20f);

    private static Mesh Made(Action<ModelBuilder> make)
    {
        var b = new ModelBuilder();
        make(b);
        var node = b.Build("Part");
        var mesh = node.Mesh;
        node.Free();
        return mesh;
    }

    public override void _Process(double delta)
    {
        if (_sim.Movers.Count == 0 && _rigs.Count == 0) return;
        foreach (var h in _sim.Hoists.All)
        {
            if (!_rigs.TryGetValue(h, out var rig)) _rigs[h] = rig = Build(h);
            rig.Root.Visible = _view?.IsHidden(rig.Cell) != true && Shows?.Invoke(h) != false;
            if (rig.Root.Visible) Move(h, rig);
        }
        if (_rigs.Count == _sim.Hoists.Count) return;
        _gone.Clear();
        // A load makes new ones.
        foreach (var h in _rigs.Keys) if (_sim.Hoists.Find(h.Name) != h) _gone.Add(h);
        foreach (var h in _gone)
        {
            _rigs[h].Root.QueueFree();
            _rigs.Remove(h);
        }
    }

    // ---- where things are ----

    /// <summary>The upper edge of a body in a rectangle, seen from its origin: from corner to corner, at the height of its deck or roof.</summary>
    private static (Vector3 Low, Vector3 High) DeckOf(Mover m)
    {
        var (low, high) = (new Vector3(float.MaxValue, 0, float.MaxValue), new Vector3(float.MinValue, float.MinValue, float.MinValue));
        foreach (var c in m.Body.Cells) Take(c.Offset, 1, 1, 1);
        foreach (var f in m.Body.Faces) Take(f.Offset, f.Axis == Axis.X ? 0 : 1, f.Axis == Axis.Y ? 0 : 1, f.Axis == Axis.Z ? 0 : 1);
        return (low with { Y = high.Y }, high);

        void Take(Int3 o, int x, int y, int z)
        {
            low = new(Mathf.Min(low.X, o.X), 0, Mathf.Min(low.Z, o.Z));
            high = new(Mathf.Max(high.X, o.X + x), Mathf.Max(high.Y, o.Y + y), Mathf.Max(high.Z, o.Z + z));
        }
    }

    private static Vector3 At(Mover m) => new((float)m.X, (float)m.Y, (float)m.Z);

    /// <summary>Above the middle of the deck, where the slings come together.</summary>
    private float SlingsOver(Vector3 deck) => Mathf.Max(0.5f, Headroom - deck.Y);

    private static (int Low, int High) PathOf(Mover m) => (m.Points.Min(p => p.Cell.Y), m.Points.Max(p => p.Cell.Y));

    // ---- building ----

    private Rig Build(Hoist h)
    {
        var rig = new Rig { Root = new Node3D { Name = h.Name } };
        IsoCamera.IgnoreHeight(rig.Root);
        AddChild(rig.Root);
        var (low, high) = DeckOf(h.Mover);
        var foot = h.Mover.Points[0].Cell;
        var (bottom, top) = PathOf(h.Mover);
        var middle = new Vector3(foot.X, 0, foot.Z) + ((low + high) / 2) with { Y = 0 };
        float wheels = top + high.Y + SlingsOver(high) + WheelRadius + 0.35f;
        var (from, to) = (middle, middle);
        float before = (high.Z - low.Z) / 2, after = before;
        bool loose = false;
        if (h.Other is { } other)
        {
            var (l, u) = DeckOf(other);
            var there = other.Points[0].Cell;
            to = new Vector3(there.X, 0, there.Z) + ((l + u) / 2) with { Y = 0 };
            wheels = Mathf.Max(wheels, PathOf(other).High + u.Y + SlingsOver(u) + WheelRadius + 0.35f);
        }
        else if (h.Spec.Counterweight > 0)
        {
            to = middle + (Beside?.Invoke(h) ?? new Vector3(0, 0, (high.Z - low.Z) / 2 + 0.15f + WeightWide / 2)) with { Y = 0 };
            loose = true;
        }
        var along = to - from;
        along = along.LengthSquared() > 0.01f ? along.Normalized() : Vector3.Back;
        if (Mathf.Abs(along.X) > 0.7f) before = after = (high.X - low.X) / 2;
        if (loose) after = WeightWide / 2;
        rig.Axis = along.Cross(Vector3.Up).Normalized();
        rig.Cell = new(Mathf.FloorToInt(from.X), Mathf.FloorToInt(wheels), Mathf.FloorToInt(from.Z));

        // The rope goes over both wheels, so each stands a little inwards of what hangs on it.
        bool two = to != from;
        rig.Falls.Add(AddFall(h.Mover, from + Vector3.Up * wheels, along, two ? 1 : -1));
        if (h.Other != null) rig.Falls.Add(AddFall(h.Other, to + Vector3.Up * wheels, along, -1));
        else if (loose)
        {
            var fall = AddFall(null, to + Vector3.Up * wheels, along, -1);
            float tall = Mathf.Clamp(h.Spec.Counterweight / 1000f / 4000 / (WeightWide * WeightWide), 0.25f, 1.9f);
            var b = new ModelBuilder();
            b.Add(ModelKit.Box(b.Paint(Iron.Darkened(0.2f), 0.6f), new(WeightWide, tall, WeightWide), 0.04f));
            b.Add(ModelKit.Ring(b.Paint(Iron, 0.4f), 0.07f, 0.03f), new(0, tall / 2 + 0.05f, 0), new(90, 0, 0));
            rig.Root.AddChild(fall.Weight = b.Build("Weight"));
            (fall.Tied, fall.Weight.Position) = (tall / 2 + 0.1f, new(to.X, 0, to.Z));
            rig.Falls.Add(fall);
        }
        if (two)
        {
            var across = Rope(rig.Root);
            Stretch(across, rig.Falls[0].Wheel.Position + Vector3.Up * WheelRadius, rig.Falls[1].Wheel.Position + Vector3.Up * WheelRadius);
        }
        if (Frame) AddFrame(rig, from - along * (before + 0.22f), to + along * (after + 0.22f), bottom, wheels);

        // The brake: a red shoe on the rim, there while it is on.
        var shoe = new ModelBuilder();
        shoe.Add(ModelKit.Box(shoe.Paint(Red, 0.5f, 0.6f), new(0.2f, 0.12f, 0.34f), 0.03f));
        rig.Shoe = shoe.Build("Brake");
        rig.Shoe.Transform = new(Facing(rig.Axis), rig.Falls[0].Wheel.Position + Vector3.Down * (WheelRadius + 0.08f));
        rig.Root.AddChild(rig.Shoe);

        if (h.Spec.Node is { } name && _sim.NetworksIfAny?.FindNode(name) is { } node)
        {
            rig.Drum = new Vector3(node.Cell.X + 0.5f, node.Cell.Y + 0.5f, node.Cell.Z + 0.5f);
            rig.Root.AddChild(rig.DrumNode = new MeshInstance3D { Name = "Drum", Mesh = _drum, Position = rig.Drum });
            rig.ToDrum = Rope(rig.Root);
            var wheel = rig.Falls[0].Wheel.Position;
            var way = (rig.Drum - wheel) with { Y = 0 };
            way = way.LengthSquared() > 0.01f ? way.Normalized() : along;
            Stretch(rig.ToDrum, wheel + Vector3.Up * WheelRadius, rig.Drum + way * DrumRadius);
        }
        return rig;

        Fall AddFall(Mover? of, Vector3 over, Vector3 way, int inwards)
        {
            var wheel = new MeshInstance3D { Name = "Wheel", Mesh = _wheel, Position = over + way * (inwards * WheelRadius) };
            rig.Root.AddChild(wheel);
            var fall = new Fall { Wheel = wheel, Off = over, Rope = Rope(rig.Root) };
            for (int i = 0; of != null && i < 4; i++) fall.Slings.Add(Rope(rig.Root));
            return fall;
        }
    }

    private void AddFrame(Rig rig, Vector3 a, Vector3 b, float bottom, float wheels)
    {
        var frame = new ModelBuilder();
        var wood = frame.Paint(Beam, 0.85f);
        var turned = Facing(rig.Axis);
        foreach (var post in new[] { a, b })
            frame.Place(ModelKit.Box(wood, new(0.16f, wheels + 0.1f - bottom, 0.16f), 0.02f), new(turned, new Vector3(post.X, (wheels + 0.1f + bottom) / 2, post.Z)));
        // Two beams with the wheels between them.
        foreach (float side in new[] { -0.17f, 0.17f })
            frame.Place(ModelKit.Box(wood, new(0.08f, 0.16f, (b - a).Length() + 0.16f), 0.02f), new(turned, (a + b) / 2 + Vector3.Up * wheels + rig.Axis * side));
        rig.Root.AddChild(frame.Build("Frame"));
    }

    /// <summary>X along the axis of the wheels, Y up.</summary>
    private static Basis Facing(Vector3 axis) => new(axis, Vector3.Up, axis.Cross(Vector3.Up));

    private MeshInstance3D Rope(Node3D root)
    {
        var rope = new MeshInstance3D { Name = "Rope", Mesh = _rope };
        root.AddChild(rope);
        return rope;
    }

    private static void Stretch(MeshInstance3D rope, Vector3 a, Vector3 b)
    {
        var way = b - a;
        float length = way.Length();
        rope.Visible = length > 0.01f;
        if (!rope.Visible) return;
        way /= length;
        var side = (Mathf.Abs(way.Y) > 0.9f ? Vector3.Right : Vector3.Up).Cross(way).Normalized();
        rope.Transform = new(new Basis(side, way * length, side.Cross(way)), (a + b) / 2);
    }

    // ---- moving ----

    private void Move(Hoist h, Rig rig)
    {
        rig.Shoe!.Visible = h.Braked;
        if (h.Mover.Y == rig.Height) return;
        rig.Height = h.Mover.Y;
        var (bottom, _) = PathOf(h.Mover);
        float up = (float)(h.Mover.Y - bottom);
        Hang(rig, rig.Falls[0], h.Mover);
        if (h.Other != null) Hang(rig, rig.Falls[1], h.Other);
        else if (rig.Falls.Count > 1)
        {
            var fall = rig.Falls[1];
            var (low, high) = PathOf(h.Mover);
            // As far below the top as the mover is above the bottom; it never touches the ground.
            fall.Weight!.Position = fall.Weight.Position with { Y = low + (high - low - up) + 0.15f + fall.Tied - 0.1f };
            Stretch(fall.Rope, fall.Weight.Position + Vector3.Up * fall.Tied, fall.Off);
        }
        foreach (var fall in rig.Falls) fall.Wheel.Basis = new Basis(rig.Axis, up / WheelRadius) * Facing(rig.Axis);
        if (rig.DrumNode != null) rig.DrumNode.Basis = new Basis(rig.Axis, up / DrumRadius) * Facing(rig.Axis);
    }

    private void Hang(Rig rig, Fall fall, Mover m)
    {
        var (low, high) = DeckOf(m);
        var at = At(m);
        var knot = at + (low + high) / 2 + Vector3.Up * SlingsOver(high);
        for (int i = 0; i < fall.Slings.Count; i++)
        {
            var corner = new Vector3(i % 2 == 0 ? low.X + 0.06f : high.X - 0.06f, high.Y, i < 2 ? low.Z + 0.06f : high.Z - 0.06f);
            Stretch(fall.Slings[i], at + corner, knot);
        }
        Stretch(fall.Rope, knot, fall.Off);
    }
}
