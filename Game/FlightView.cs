using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>
/// Shows what flies (<see cref="FlightSim"/>) and what rolls (<see cref="RollSim"/>), in any game:
/// <c>AddChild(FlightView.Create(sim, entityView))</c>. The models are those of the <see cref="EntityView"/>.
///
/// Something in the air is nowhere in the store, so it is drawn from its flight: turned along its way if it is something that sticks
/// in walls, tumbling if not. Something that rolls stands in whole cells; its node is put to the exact place and turned by as far as it
/// has rolled. Where it is follows from the state alone, also right after a load; the events only add dust.
/// Between two ticks both are drawn on the line they are moving along, so that they are as smooth as the screen is fast,
/// and stand still at once when the simulation does.
/// </summary>
public sealed partial class FlightView : Node3D
{
    /// <summary>How long something that has come down takes to its place in the middle of its cell.</summary>
    private const float SettleSeconds = 0.14f;
    /// <summary>From this speed on, in m/s, there is a streak behind it.</summary>
    private const float StreakFrom = 9;

    /// <summary>Tells how far between two ticks the picture is.</summary>
    private struct Beat
    {
        private int _ticks;
        private ulong _at;

        /// <summary>By which part of a tick the picture is behind the state: 0 to 1, and 0 while no time passes.</summary>
        public float Behind(int ticks)
        {
            ulong now = Engine.GetPhysicsFrames();
            if (ticks != _ticks) (_ticks, _at) = (ticks, now);
            return _at == now ? 1 - (float)Engine.GetPhysicsInterpolationFraction() : 0;
        }
    }

    private sealed class InAir
    {
        public required Node3D Node;
        public required Vector3 Middle;
        public required MeshInstance3D Streak;
        public Beat Beat;
        public bool Seen;
    }

    private sealed class Rolling
    {
        public Beat Beat;
        /// <summary>As it has turned until now, and how far it had rolled then.</summary>
        public Basis Turn = Basis.Identity;
        public Vector2 Rolled;
        /// <summary>What was written to its node last, and the place it had there: at rest the <see cref="EntityView"/> says where it is.</summary>
        public Transform3D Written;
        public Vector3 Place;
        public bool Moving;
        public float Dust;
    }

    private Simulation _sim = null!;
    private EntityView _things = null!;
    private SoftPuffs _puffs = null!;
    private readonly Dictionary<int, InAir> _inAir = new();
    private readonly Dictionary<int, Rolling> _rolling = new();
    private readonly Dictionary<int, (Transform3D From, Transform3D To, Int3 Cell, float Gone)> _settling = new();
    private readonly Dictionary<EntityShape, (Node3D Node, Vector3 Middle)> _built = new();
    private readonly List<int> _gone = new();
    private readonly StandardMaterial3D _streak = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        AlbedoColor = new Color(1, 0.96f, 0.82f, 0.62f), DisableReceiveShadows = true, DisableFog = true,
    };
    private Mesh _streakMesh = null!;

    /// <summary>Is something in this cell to be seen? For fog of war and the cutaway. Null shows all.</summary>
    public Func<Int3, bool>? Shows { get; set; }

    /// <summary>Which types fly with their front (+Z, away from the wall they stick in) behind them. The others tumble.</summary>
    public Func<EntityDef, bool> Points { get; set; } = def => def.Flies is { SticksFrom: not null };

    /// <summary>The colour of the dust that rolling things raise.</summary>
    public Color Dust { get; set; } = new(0.80f, 0.72f, 0.58f, 0.55f);

    public static FlightView Create(Simulation sim, EntityView things)
    {
        // After the entities, whose nodes are moved on here.
        var view = new FlightView { Name = "FlightView", _sim = sim, _things = things, ProcessPriority = 11 };
        // Thick where the thing is and running out behind it, so that one picture is enough to tell where it is going.
        view._streakMesh = SoftMesh.Loft(view._streak, new Ring[] { new(-0.5f, 0.05f, 0.05f), new(0.5f, 0.002f, 0.002f) }, 8, smoothing: 1);
        view.AddChild(view._puffs = SoftPuffs.Create(200));
        sim.World.Reloaded += view.OnReloaded;
        sim.Flights.Happened += view.OnFlight;
        sim.Rolling.Happened += view.OnRoll;
        return view;
    }

    public override void _ExitTree()
    {
        _sim.World.Reloaded -= OnReloaded;
        _sim.Flights.Happened -= OnFlight;
        _sim.Rolling.Happened -= OnRoll;
        foreach (var (node, _) in _built.Values) node.Free();
        _built.Clear();
    }

    private void OnReloaded()
    {
        foreach (var f in _inAir.Values) f.Node.QueueFree();
        _inAir.Clear();
        _rolling.Clear();
        _settling.Clear();
        _puffs.Clear();
    }

    private static Vector3 V(Vec3d v) => new((float)v.X, (float)v.Y, (float)v.Z);

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        ShowFlying(dt);
        ShowRolling(dt);
    }

    // ---- in the air ----

    private void ShowFlying(float dt)
    {
        foreach (var flight in _sim.Flights.All)
        {
            int id = flight.Thing.Id;
            if (!_inAir.TryGetValue(id, out var f)) _inAir[id] = f = Make(flight.Thing);
            _settling.Remove(id);
            f.Seen = true;
            var way = V(flight.Velocity);
            float behind = f.Beat.Behind(flight.Ticks), seconds = Mathf.Max(flight.Ticks - behind, 0) * (float)Simulation.TickSeconds, speed = way.Length();
            var at = V(flight.Position) - way * (behind * (float)Simulation.TickSeconds);
            var turn = Points(flight.Thing.Def) ? Along(-way) : Tumbling(way, seconds);
            f.Node.Transform = new Transform3D(turn, at - turn * f.Middle);
            f.Node.Visible = Shows?.Invoke(flight.Cell) != false;

            float streak = speed < StreakFrom ? 0 : Mathf.Min(speed * Mathf.Min(seconds, 0.13f), 2.2f);
            f.Streak.Visible = f.Node.Visible && streak > 0.05f;
            if (f.Streak.Visible) f.Streak.Transform = new Transform3D(Along(-way) * Basis.FromScale(new(1, 1, streak)) * new Basis(Vector3.Right, Mathf.Pi / 2), at - way / speed * (streak / 2));
        }

        _gone.Clear();
        foreach (var (id, f) in _inAir)
        {
            if (!f.Seen) _gone.Add(id);
            f.Seen = false;
        }
        foreach (int id in _gone)
        {
            var f = _inAir[id];
            // Where it lies now the EntityView shows; it only has not to jump there.
            if (_sim.World.Entities.Get(id) is { Placement: EntityPlacement.Cells or EntityPlacement.Face } e && _things.NodeOf(id) is { } node)
                _settling[id] = (f.Node.Transform, node.Transform, e.Cell, 0);
            f.Node.QueueFree();
            f.Streak.QueueFree();
            _inAir.Remove(id);
        }
        if (_settling.Count > 0) Settle(dt);
    }

    private void Settle(float dt)
    {
        _gone.Clear();
        _gone.AddRange(_settling.Keys);
        foreach (int id in _gone)
        {
            var (from, to, cell, gone) = _settling[id];
            // Picked up or pushed on in the meantime: that is not our business.
            if (_sim.World.Entities.Get(id) is not { Placement: EntityPlacement.Cells or EntityPlacement.Face } e || e.Cell != cell || _things.NodeOf(id) is not { } node)
            {
                _settling.Remove(id);
                continue;
            }
            gone = Mathf.Min(gone + dt / SettleSeconds, 1);
            node.Transform = gone >= 1 ? to : from.InterpolateWith(to, Mathf.SmoothStep(0, 1, gone));
            if (gone >= 1) _settling.Remove(id);
            else _settling[id] = (from, to, cell, gone);
        }
    }

    private InAir Make(Entity e)
    {
        var def = e.Def;
        var model = _things.Models.For(def);
        var size = new Vector3(def.Size.X, def.Size.Y, def.FaceMounted ? 2 * ChunkMesher.WallHalf : def.Size.Z);
        Color? tint = e.Get("tint") is { Kind: EntityValueKind.Text } text ? Color.FromString(text.AsText, Colors.Magenta) : null;
        var shape = new EntityShape(def, size, size.Y, _things.Models.StyleOf(e), tint, false, model.Variant?.Invoke(e, _sim.World));
        Node3D body;
        Vector3 middle;
        if (model.Shared)
        {
            if (!_built.TryGetValue(shape, out var made))
            {
                var proto = model.Build(shape);
                _built[shape] = made = (proto, MiddleOf(proto));
            }
            (body, middle) = ((Node3D)made.Node.Duplicate(), made.Middle);
        }
        else
        {
            body = model.Build(shape);
            middle = MiddleOf(body);
        }
        // Held together, so that the pose of the model itself is kept.
        var node = new Node3D { Name = $"Flying_{e.Id}" };
        node.AddChild(body);
        IsoCamera.IgnoreHeight(node);
        var streak = new MeshInstance3D { Mesh = _streakMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        IsoCamera.IgnoreHeight(streak);
        AddChild(node);
        AddChild(streak);
        return new InAir { Node = node, Streak = streak, Middle = middle };
    }

    private static Vector3 MiddleOf(Node3D model)
    {
        Aabb? all = null;
        Collect(model, model.Transform);
        return all?.GetCenter() ?? Vector3.Zero;

        void Collect(Node node, Transform3D at)
        {
            if (node is Node3D place && node != model) at *= place.Transform;
            if (node is MeshInstance3D { Mesh: { } mesh })
            {
                var box = at * mesh.GetAabb();
                all = all?.Merge(box) ?? box;
            }
            for (int i = 0, n = node.GetChildCount(); i < n; i++) Collect(node.GetChild(i), at);
        }
    }

    /// <summary>With +Z along a direction.</summary>
    private static Basis Along(Vector3 way)
    {
        if (way.LengthSquared() < 1e-6f) return Basis.Identity;
        var front = way.Normalized();
        var side = (Mathf.Abs(front.Y) > 0.99f ? Vector3.Right : Vector3.Up).Cross(front).Normalized();
        return new Basis(side, front.Cross(side), front);
    }

    /// <summary>Head over heels in the direction it flies, a little askew.</summary>
    private static Basis Tumbling(Vector3 way, float seconds)
    {
        var flat = new Vector3(way.X, 0, way.Z);
        var axis = flat.LengthSquared() < 0.01f ? Vector3.Right : Vector3.Up.Cross(flat.Normalized());
        return new Basis((axis + new Vector3(0, 0.35f, 0)).Normalized(), seconds * 9);
    }

    // ---- on the ground ----

    private void ShowRolling(float dt)
    {
        foreach (var roll in _sim.Rolling.All)
        {
            var e = roll.Thing;
            if (_things.NodeOf(e.Id) is not { } node) continue;
            bool known = _rolling.TryGetValue(e.Id, out var r);
            if (!known) _rolling[e.Id] = r = new Rolling();
            float behind = r!.Beat.Behind(roll.Ticks) * (float)Simulation.TickSeconds, radius = e.Def.Size.Y / 2f;
            var way = new Vector3(roll.Direction.X, 0, roll.Direction.Z) * (float)roll.Speed;
            var at = V(roll.Position) - (way + Vector3.Down * (float)roll.FallSpeed) * behind;

            var rolled = new Vector2((float)roll.Rolled.X, (float)roll.Rolled.Z) - new Vector2(way.X, way.Z) * behind;
            // Set going anew it counts from nothing again, and goes on from how it lay.
            var more = r.Moving ? rolled - r.Rolled : rolled;
            float far = more.Length();
            if (far > 1e-5f) r.Turn = (new Basis(Vector3.Up.Cross(new Vector3(more.X, 0, more.Y) / far).Normalized(), far / radius) * r.Turn).Orthonormalized();
            (r.Rolled, r.Moving) = (rolled, true);
            Write(node, r, e, at, radius);

            r.Dust -= far;
            if (r.Dust <= 0 && !roll.Falling && roll.Speed > 0.8 && node.IsVisibleInTree() && Shows?.Invoke(e.Cell) != false)
            {
                r.Dust = 0.35f;
                float side = (GD.Randf() - 0.5f) * 1.4f * radius;
                _puffs.Add(at + new Vector3(way.Z, 0, -way.X).Normalized() * side - way.Normalized() * radius * 0.7f + Vector3.Up * 0.1f, Dust, 0.35f + 0.25f * radius, 0.35f, 1.1f);
            }
        }

        _gone.Clear();
        foreach (var (id, r) in _rolling)
        {
            if (_sim.World.Entities.Get(id) is not { } e || _things.NodeOf(id) is not { } node) { _gone.Add(id); continue; }
            if (_sim.Rolling.Of(e) != null) continue;
            r.Moving = false;
            if (e.Placement != EntityPlacement.Cells) { _gone.Add(id); continue; }
            // At rest it lies as it came to lie, wherever the EntityView puts it.
            if (node.Transform != r.Written) r.Place = node.Transform.Origin;
            Write(node, r, e, r.Place, e.Def.Size.Y / 2f);
        }
        foreach (int id in _gone) _rolling.Remove(id);
    }

    private static void Write(Node3D node, Rolling r, Entity e, Vector3 at, float radius)
    {
        var turn = r.Turn * new Basis(Vector3.Up, e.Rotation * Mathf.Pi / 2);
        r.Place = at;
        node.Transform = new Transform3D(turn, at + Vector3.Up * radius - turn * (Vector3.Up * radius));
        r.Written = node.Transform;
    }

    // ---- dust ----

    private void OnFlight(FlightNews n)
    {
        if (Shows?.Invoke(n.Cell) == false) return;
        var at = V(n.Point);
        switch (n.Kind)
        {
            case FlightNewsKind.HitWall or FlightNewsKind.Stuck when n.Strength > 20:
                Cloud(at, 2, 0.16f);
                break;
            case FlightNewsKind.Landed when n.Into != null:
                Cloud(at, 3, 0.2f);
                break;
            case FlightNewsKind.Broke or FlightNewsKind.BrokeThing:
                Cloud(at, 6, 0.4f);
                break;
        }
    }

    private void OnRoll(RollNews n)
    {
        if (Shows?.Invoke(n.Cell) == false) return;
        var size = _sim.World.EntityDefs.TryGet(n.Type, out var def) ? def.Size : new Int3(1, 1, 1);
        var foot = new Vector3(n.Cell.X + size.X / 2f, n.Cell.Y + 0.1f, n.Cell.Z + size.Z / 2f);
        if (n.Kind is RollNewsKind.Landed or RollNewsKind.Filled) Cloud(foot + Vector3.Up * (n.Kind == RollNewsKind.Filled ? size.Y : 0), 14, 0.45f * size.X, size.X * 0.55f);
        else if (n.Kind is RollNewsKind.HitWall or RollNewsKind.HitThing or RollNewsKind.BrokeThing) Cloud(foot + Vector3.Up * size.Y / 2f, 6, 0.4f, size.X * 0.4f);
    }

    private void Cloud(Vector3 at, int count, float radius, float spread = 0.1f)
    {
        for (int i = 0; i < count; i++)
        {
            float angle = i * 2.399963f;
            _puffs.Add(at + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * spread * Mathf.Sqrt((i + 0.5f) / count), Dust, radius * (0.8f + 0.4f * GD.Randf()), 0.3f, 0.9f + 0.5f * GD.Randf(), 0.04f * i / count);
        }
    }
}
