using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>
/// Draws what hoists hang on (<see cref="HoistSim"/>): the ropes, the wheels, the counterweight, the drum on the shaft and a plain frame that holds
/// it all. The movers themselves are drawn by <see cref="MoverView"/>. Everything follows <see cref="Mover.Position"/>, so nothing has to be told to it,
/// not even after a load. What the parts look like stands in <see cref="HoistLook"/>.
/// <c>AddChild(HoistView.Create(sim, worldView))</c>.
/// </summary>
public sealed partial class HoistView : Node3D
{
    private const float WheelRadius = HoistLook.WheelRadius, DrumRadius = HoistLook.DrumRadius, WeightWide = HoistLook.WeightWide;
    /// <summary>The head wheel stands so far above the beams' middle that it clears them.</summary>
    private const float HeadOver = WheelRadius + 0.26f;

    /// <summary>One wheel and what hangs from it.</summary>
    private sealed class Fall
    {
        /// <summary>None where the rope goes straight to the head wheel.</summary>
        public Node3D? Wheel;
        /// <summary>Where the rope leaves the wheel, going down.</summary>
        public Vector3 Off;
        public required MeshInstance3D Rope;
        public readonly List<MeshInstance3D> Slings = new();
        public Node3D? Weight, Cage;
        /// <summary>Of the weight: from its middle to where the rope is tied.</summary>
        public float Tied;
    }

    private sealed class Rig
    {
        public required Node3D Root;
        /// <summary>Of the wheels, and of the head wheel and the drum: when the mover rises they turn about it by the right hand.</summary>
        public Vector3 Axis, Drives;
        public Node3D? Drum, Shoe, Head, Short, Fed;
        public NetworkNode? Winch;
        /// <summary>The axle of the drum.</summary>
        public Vector3 Lies;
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
    private HoistLook _look = HoistLook.Plain;

    public static HoistView Create(Simulation sim, WorldView? view = null, HoistLook? look = null)
    {
        look ??= HoistLook.Plain;
        // After the movers' view, before the things.
        return new HoistView { Name = "Hoists", _sim = sim, _view = view, _look = look, ProcessPriority = 6, _rope = Made(look.Rope), _wheel = Made(look.Wheel), _drum = Made(look.Drum) };
    }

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

    /// <summary>How high a cage is.</summary>
    private float CageOver(Vector3 deck) => SlingsOver(deck) - 0.35f;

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
        rig.Axis = Vector3.Up.Cross(along);
        // The drum lies in the shaft that turns it. Its rope comes from a wheel that faces it, above the others.
        var drum = h.Spec.Node is { } name && _sim.NetworksIfAny?.FindNode(name) is { } node ? node : null;
        Vector3 toDrum = along, head = default;
        if (drum != null)
        {
            var way = new Vector3(drum.Cell.X + 0.5f, 0, drum.Cell.Z + 0.5f) - from;
            if (way.LengthSquared() > 0.01f) toDrum = way.Normalized();
            rig.Drives = Vector3.Up.Cross(toDrum);
            head = from + toDrum * WheelRadius + Vector3.Up * (wheels + HeadOver);
        }
        rig.Cell = new(Mathf.FloorToInt(from.X), Mathf.FloorToInt(wheels), Mathf.FloorToInt(from.Z));

        // The rope goes over both wheels, so each stands a little inwards of what hangs on it.
        bool two = to != from;
        bool alone = drum != null && !two;
        rig.Falls.Add(AddFall(h.Mover, from + Vector3.Up * wheels, along, two ? 1 : -1, wheel: !alone));
        if (drum != null) rig.Falls[0].Off = from + Vector3.Up * head.Y;
        if (h.Other != null) rig.Falls.Add(AddFall(h.Other, to + Vector3.Up * wheels, along, -1));
        else if (loose)
        {
            var fall = AddFall(null, to + Vector3.Up * wheels, along, -1);
            float tall = Mathf.Clamp(h.Spec.Counterweight / 1000f / 4000 / (WeightWide * WeightWide), 0.25f, 1.9f);
            var b = new ModelBuilder();
            _look.Weight(b, tall);
            rig.Root.AddChild(fall.Weight = b.Build("Weight"));
            (fall.Tied, fall.Weight.Position) = (tall / 2 + 0.1f, new(to.X, 0, to.Z));
            rig.Falls.Add(fall);
        }
        if (two)
        {
            var across = Rope(rig.Root);
            Stretch(across, rig.Falls[0].Wheel!.Position + Vector3.Up * WheelRadius, rig.Falls[1].Wheel!.Position + Vector3.Up * WheelRadius);
        }
        if (_look.Frame is { } frame)
        {
            var b = new ModelBuilder();
            var foot1 = from - along * (before + 0.22f);
            var foot2 = to + along * (after + 0.22f);
            frame(b, new(foot1 with { Y = bottom }, foot2 with { Y = bottom }, wheels, drum != null ? head : null, toDrum));
            rig.Root.AddChild(b.Build("Frame"));
        }
        if (drum != null)
        {
            if (_look.Cage is { } cage)
            {
                var b = new ModelBuilder();
                cage(b, low, high with { Y = high.Y + CageOver(high) }, along);
                rig.Root.AddChild(rig.Falls[0].Cage = b.Build("Cage"));
            }
            rig.Root.AddChild(rig.Head = new MeshInstance3D { Name = "Head", Mesh = _wheel, Position = head });
            // A machine lies as it was built, at 0 with its axle along X; without one the drum lies across its rope.
            var machine = _sim.MachinesIfAny?.All.FirstOrDefault(m => m.Entity != null && m.Node == drum)?.Entity;
            var axle = machine != null ? (machine.Rotation & 1) == 0 ? Vector3.Right : Vector3.Back : Mathf.Abs(rig.Drives.X) > Mathf.Abs(rig.Drives.Z) ? Vector3.Right : Vector3.Back;
            if (axle.Dot(rig.Drives) < 0) axle = -axle;
            var at = new Vector3(drum.Cell.X + 0.5f, drum.Cell.Y + 0.5f, drum.Cell.Z + 0.5f);
            if (_look.Stand is { } stand && machine == null)
            {
                var b = new ModelBuilder();
                stand(b);
                var made = b.Build("Stand");
                made.Transform = new(Facing(axle), at);
                rig.Root.AddChild(made);
            }
            if (_look.Lamps is { } lamps)
            {
                Node3D Lamp(string name, Action<ModelBuilder> make)
                {
                    var b = new ModelBuilder();
                    make(b);
                    var lamp = b.Build(name);
                    lamp.Transform = new(Facing(axle), at);
                    rig.Root.AddChild(lamp);
                    return lamp;
                }
                Lamp("Lamps", lamps.Post);
                (rig.Short, rig.Fed) = (Lamp("Short", lamps.Short), Lamp("Fed", lamps.Fed));
            }
            (rig.Lies, rig.Winch) = (axle, drum);
            rig.Root.AddChild(rig.Drum = new MeshInstance3D { Name = "Drum", Mesh = _drum, Position = at });
            Stretch(Rope(rig.Root), head + Vector3.Up * WheelRadius, at + Vector3.Up * DrumRadius);
        }

        // The brake: a shoe on the rim, there while it is on. On the head wheel it lies on the side of the drum.
        var shoe = new ModelBuilder();
        _look.Brake(shoe);
        rig.Shoe = shoe.Build("Brake");
        var (axis, rim, hub) = rig.Falls[0].Wheel is { } w ? (rig.Axis, Vector3.Up, w.Position) : (rig.Drives, -toDrum, head);
        rig.Shoe.Transform = new(new Basis(axis, rim, axis.Cross(rim)), hub - rim * (WheelRadius + 0.08f));
        rig.Root.AddChild(rig.Shoe);
        return rig;

        Fall AddFall(Mover? of, Vector3 over, Vector3 way, int inwards, bool wheel = true)
        {
            var disc = wheel ? new MeshInstance3D { Name = "Wheel", Mesh = _wheel, Position = over + way * (inwards * WheelRadius) } : null;
            if (disc != null) rig.Root.AddChild(disc);
            var fall = new Fall { Wheel = disc, Off = over, Rope = Rope(rig.Root) };
            for (int i = 0; of != null && i < 4; i++) fall.Slings.Add(Rope(rig.Root));
            return fall;
        }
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
        if (rig.Short != null)
        {
            bool fed = Fed(h, rig.Winch!);
            (rig.Short.Visible, rig.Fed!.Visible) = (!fed, fed);
        }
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
        foreach (var fall in rig.Falls) if (fall.Wheel != null) fall.Wheel.Basis = new Basis(rig.Axis, up / WheelRadius) * Facing(rig.Axis);
        if (rig.Drum == null) return;
        rig.Head!.Basis = new Basis(rig.Drives, up / WheelRadius) * Facing(rig.Drives);
        rig.Drum.Basis = new Basis(rig.Lies, up / DrumRadius) * Facing(rig.Lies);
    }

    /// <summary>Does the winch get what it needs to turn, or would it if somebody called? A shaft can be read at any time, a wire only when it fails.</summary>
    private bool Fed(Hoist h, NetworkNode winch)
    {
        if (!winch.Enabled) return false;
        var port = winch.Def.Ports[0];
        return (port.Medium != PlantKit.Rotation || _sim.Networks.Reading(winch, 0) >= port.From) && _sim.Hoists.StateOf(h) != HoistState.NoPower;
    }

    private void Hang(Rig rig, Fall fall, Mover m)
    {
        var (low, high) = DeckOf(m);
        var at = At(m);
        var knot = at + (low + high) / 2 + Vector3.Up * SlingsOver(high);
        if (fall.Cage != null) fall.Cage.Position = at;
        float tied = high.Y + (fall.Cage != null ? CageOver(high) : 0);
        for (int i = 0; i < fall.Slings.Count; i++)
        {
            var corner = new Vector3(i % 2 == 0 ? low.X + 0.06f : high.X - 0.06f, tied, i < 2 ? low.Z + 0.06f : high.Z - 0.06f);
            Stretch(fall.Slings[i], at + corner, knot);
        }
        Stretch(fall.Rope, knot, fall.Off);
    }
}
