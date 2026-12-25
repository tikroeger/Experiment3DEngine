using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>What <see cref="TrapView"/> looks like, as data.</summary>
public sealed record TrapStyle
{
    /// <summary>How the ground is marked where somebody of the party knows of a danger.</summary>
    public OverlayStyle Danger { get; init; } = new(new Color(1.0f, 0.42f, 0.16f)) { Fill = 0.20f, LowFill = 0.20f, Line = 0.55f, LineWidth = 0.045f, CellHint = 0, Layer = -1, FadeSeconds = 0.4f };
    /// <summary>The slab spikes come out of.</summary>
    public Color Stone { get; init; } = new(0.72f, 0.61f, 0.44f);
    /// <summary>The holes in walls that something is shot out of.</summary>
    public Color Hole { get; init; } = new(0.07f, 0.055f, 0.045f);
    /// <summary>By how much what pours in is darker than its material, 0 to 1.</summary>
    public float StreamShade { get; init; } = 0.22f;
    /// <summary>How long spikes take to come out, and to go back.</summary>
    public float OutSeconds { get; init; } = 0.09f;
    public float BackSeconds { get; init; } = 0.35f;
}

/// <summary>
/// Shows what traps do (<see cref="TrapSim"/>), in any game: spikes that come out of the ground, sand and water that pour in, the holes that
/// darts come from, and the ground where it is dangerous. <c>AddChild(TrapView.Create(sim, worldView, () =&gt; party))</c>.
/// What flies and rolls is drawn by <see cref="FlightView"/>, parts of the building that move by <see cref="MoverView"/>, plates
/// and wires by the <see cref="EntityView"/>, which has to be told what not to show: <c>things.Shows = e =&gt; !traps.Conceals(e)</c>.
///
/// Nothing gives away a trap that nobody of the party knows, before it has gone off. All follows from the state of the simulation, so it
/// is right at once after a load.
/// </summary>
public sealed partial class TrapView : Node3D
{
    private sealed class Blades
    {
        public required Node3D Node, Slab, Spikes;
        public float Out;
        public bool Goal, Known;
    }

    private sealed class Stream
    {
        public required MeshInstance3D Node;
        public required ShaderMaterial Paint;
        public required Color Color;
        public float Strength, Puff;
        public bool On;
    }

    /// <summary>What traps are looked at anew this often, for what no event tells.</summary>
    private const double CheckSeconds = 0.15;

    private Simulation _sim = null!;
    private WorldView? _view;
    private Func<IEnumerable<Agent>> _party = null!;
    private TrapStyle _style = new();
    private CellOverlay _danger = null!;
    private SoftPuffs _puffs = null!;
    private readonly Dictionary<Int3, Blades> _blades = new();
    private readonly Dictionary<(Int3 Cell, string What), Stream> _streams = new();
    private readonly Dictionary<(Int3 Cell, Int3 Way), Node3D> _holes = new();
    private Mesh _holeMesh = null!;
    private double _checkIn;
    private bool _snap = true;

    /// <summary>Is something in this cell to be seen? For fog of war. Null shows all; what the cutaway hides is hidden in any case.</summary>
    public Func<Int3, bool>? Shows { get; set; }

    /// <summary>Mark the ground where it is dangerous.</summary>
    public bool ShowDanger { get; set; } = true;

    /// <param name="view">Its cutaway is followed; null if nothing is ever cut.</param>
    /// <param name="party">Those whose knowledge counts: what one of them knows is shown.</param>
    public static TrapView Create(Simulation sim, WorldView? view, Func<IEnumerable<Agent>> party, TrapStyle? style = null)
    {
        var traps = new TrapView { Name = "TrapView", _sim = sim, _view = view, _party = party, _style = style ?? new TrapStyle(), ProcessPriority = 12 };
        traps._danger = CellOverlay.Create(sim.World, view, traps._style.Danger);
        traps.AddChild(traps._danger);
        traps.AddChild(traps._puffs = SoftPuffs.Create(120));
        var hole = new StandardMaterial3D { AlbedoColor = traps._style.Hole, Roughness = 1, SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled };
        var rim = new StandardMaterial3D { AlbedoColor = traps._style.Stone.Darkened(0.25f), Roughness = 0.9f };
        var b = new ModelBuilder();
        b.Add(ModelKit.Disc(hole, 0.075f, 0.012f, 0.002f, 18), new(0, 0, 0.012f), new(90, 0, 0));
        b.Add(ModelKit.Ring(rim, 0.095f, 0.035f), new(0, 0, 0.008f), new(90, 0, 0));
        var made = b.Build("Hole");
        traps._holeMesh = made.Mesh;
        made.Free(); // the node; only its mesh is wanted
        sim.World.Reloaded += traps.OnReloaded;
        sim.Traps.Happened += traps.OnTrap;
        return traps;
    }

    public override void _ExitTree()
    {
        _sim.World.Reloaded -= OnReloaded;
        _sim.Traps.Happened -= OnTrap;
    }

    private void OnReloaded() => (_snap, _checkIn) = (true, 0);
    private void OnTrap(TrapNews n) => _checkIn = 0;

    /// <summary>Does somebody of the party know of a trap?</summary>
    public bool Knows(Trap trap)
    {
        foreach (var agent in _party())
            if (_sim.Traps.Knows(agent, trap)) return true;
        return !trap.Def.Hidden || trap.Marked;
    }

    /// <summary>Is a thing part of a trap nobody of the party knows, so that it is not to be drawn, pointed at or spoken of?</summary>
    public bool Conceals(Entity thing)
    {
        // A pedestal that feels is seen for what it is, a pedestal; only what lies on the ground or in the wall can be overlooked.
        if (thing.Def.Senses == null || thing.Def.BlocksMovement) return false;
        bool any = false;
        foreach (var agent in _party())
        {
            if (!_sim.Traps.IsConcealed(thing, agent)) return false;
            any = true;
        }
        return any || _sim.Traps.IsConcealed(thing, null);
    }

    private bool InSight(Int3 cell) => _view?.IsHidden(cell) != true && Shows?.Invoke(cell) != false;

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if ((_checkIn -= delta) <= 0)
        {
            _checkIn = CheckSeconds;
            LookAtTraps();
        }
        ShowActive();
        MoveBlades(dt);
        MoveStreams(dt);
        foreach (var ((cell, way), hole) in _holes) hole.Visible = InSight(cell) && !WallIsCut(cell, way);
        _snap = false;
    }

    // ---- what is known ----

    private void LookAtTraps()
    {
        var danger = new HashSet<Int3>();
        var holes = new HashSet<(Int3, Int3)>();
        foreach (var b in _blades.Values) b.Known = false;
        foreach (var trap in _sim.Traps.All)
        {
            // What has gone off can be seen by everybody.
            bool known = Knows(trap);
            if (known && ShowDanger && trap.Dangerous && (trap.Def.Avoid != 0 || trap.Def.Hidden))
                foreach (var c in _sim.Traps.CellsOf(trap))
                    if (Nav.IsStandable(_sim.World, c, ignoreFill: true)) danger.Add(c);
            if (!known && trap.Fired == 0) continue;
            foreach (var effect in trap.Def.Do.Concat(trap.Def.Back))
                switch (effect.Kind)
                {
                    case TrapEffectKind.Strike:
                        foreach (var c in Ground(effect)) BladesAt(c).Known = true;
                        break;
                    case TrapEffectKind.Shoot when effect.Facing is { } facing:
                        var way = Way(facing);
                        foreach (var box in effect.Cells)
                        foreach (var c in box.Cells())
                            if (WallBehind(c, way)) holes.Add((c, way));
                        break;
                }
        }
        _danger.Show(danger);

        foreach (var key in _holes.Keys.Where(k => !holes.Contains(k)).ToArray())
        {
            _holes[key].QueueFree();
            _holes.Remove(key);
        }
        foreach (var key in holes)
        {
            if (_holes.ContainsKey(key)) continue;
            var (cell, way) = key;
            var front = new Vector3(way.X, way.Y, way.Z);
            bool thin = _sim.World.WallBetween(cell, cell - way);
            var node = new MeshInstance3D
            {
                Mesh = _holeMesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(cell.X + 0.5f, cell.Y + 0.5f, cell.Z + 0.5f) - front * (0.5f - (thin ? ChunkMesher.WallHalf : 0)),
                Rotation = new Vector3(0, Mathf.Atan2(front.X, front.Z), 0),
            };
            AddChild(node);
            _holes[key] = node;
        }
    }

    /// <summary>One step in a direction given in degrees clockwise from north; only the four sides have a wall to come out of.</summary>
    private static Int3 Way(int facing) => ((facing % 360 + 360) % 360) switch { 0 => new(0, 0, -1), 90 => new(1, 0, 0), 180 => new(0, 0, 1), 270 => new(-1, 0, 0), _ => default };

    private bool WallBehind(Int3 cell, Int3 way) =>
        way != default && (_sim.World.WallBetween(cell, cell - way) || _sim.World.IsFullSolid(cell - way));

    private bool WallIsCut(Int3 cell, Int3 way)
    {
        if (_view == null || !_sim.World.WallBetween(cell, cell - way)) return false;
        var face = FaceRef.Between(cell, cell - way);
        return _view.Cut.IsWallHidden(face.Cell, face.Axis) || _view.Cut.IsWallLow(face.Cell, face.Axis);
    }

    /// <summary>The cells of an effect in which one can stand: where spikes have a floor to come out of.</summary>
    private IEnumerable<Int3> Ground(TrapEffect effect)
    {
        foreach (var box in effect.Cells)
        foreach (var c in box.Cells())
            if (Nav.IsStandable(_sim.World, c, ignoreFill: true)) yield return c;
    }

    // ---- what goes on ----

    private void ShowActive()
    {
        foreach (var b in _blades.Values) b.Goal = false;
        foreach (var s in _streams.Values) s.On = false;
        foreach (var (_, effect, _) in _sim.Traps.Active)
        {
            if (effect.Kind == TrapEffectKind.Strike)
                foreach (var c in Ground(effect)) BladesAt(c).Goal = true;
            else if (effect.Kind == TrapEffectKind.Pour)
                foreach (var box in effect.Cells)
                foreach (var c in box.Cells())
                    StreamAt(c, effect.Name).On = true;
        }
    }

    private Blades BladesAt(Int3 cell)
    {
        if (_blades.TryGetValue(cell, out var b)) return b;
        var node = MysteryProps.SpikeTrap(_style.Stone);
        IsoCamera.IgnoreHeight(node);
        node.Position = new Vector3(cell.X + 0.5f, Nav.FeetHeight(_sim.World, cell), cell.Z + 0.5f);
        AddChild(node);
        return _blades[cell] = new Blades { Node = node, Slab = node.GetNode<Node3D>("Slab"), Spikes = node.GetNode<Node3D>("Spikes") };
    }

    private void MoveBlades(float dt)
    {
        foreach (var b in _blades.Values)
        {
            float goal = b.Goal ? 1 : 0;
            b.Out = _snap ? goal : Mathf.MoveToward(b.Out, goal, dt / (b.Goal ? _style.OutSeconds : _style.BackSeconds));
            MysteryProps.RaiseSpikes(b.Spikes, b.Goal ? b.Out : b.Out * b.Out);
            b.Slab.Visible = b.Known || b.Out > 0;
            b.Node.Visible = InSight((Int3)Cell(b.Node.Position));
        }
        static Int3 Cell(Vector3 at) => new(Mathf.FloorToInt(at.X), Mathf.FloorToInt(at.Y + 0.01f), Mathf.FloorToInt(at.Z));
    }

    // ---- sand and water ----

    private const string StreamShader = """
        shader_type spatial;
        render_mode cull_disabled, diffuse_lambert_wrap, specular_disabled, shadows_disabled;
        uniform vec3 colour : source_color;
        uniform float strength;
        uniform float height;
        varying vec3 at;

        float grain(vec2 p) { return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453); }
        float cloud(vec2 p) {
            vec2 i = floor(p), f = fract(p);
            f = f * f * (3.0 - 2.0 * f);
            return mix(mix(grain(i), grain(i + vec2(1, 0)), f.x), mix(grain(i + vec2(0, 1)), grain(i + vec2(1, 1)), f.x), f.y);
        }
        void vertex() {
            at = VERTEX;
            float down = 0.5 - VERTEX.y;
            // Narrow where it comes out, wider and restless further down.
            float wide = (0.55 + 0.75 * sqrt(max(down, 0.0))) * strength;
            VERTEX.xz *= wide * (1.0 + 0.10 * sin(TIME * 9.0 + VERTEX.y * height * 5.0 + VERTEX.x * 20.0));
        }
        void fragment() {
            float around = atan(at.x, at.z), down = (0.5 - at.y) * height;
            // Threads that fall, drawn out in the direction of the fall.
            float threads = cloud(vec2(around * 5.0, down * 1.4 - TIME * 7.0)) * 0.6 + cloud(vec2(around * 11.0, down * 3.0 - TIME * 9.0)) * 0.4;
            float thin = smoothstep(0.14, 0.36, threads + 0.22 * strength - 0.10 * down / max(height, 0.1));
            if (thin < 0.5) discard;
            ALBEDO = colour * (0.80 + 0.35 * threads);
            ROUGHNESS = 1.0;
        }
        """;

    private static Shader? _streamCode;

    private Stream StreamAt(Int3 cell, string material)
    {
        if (_streams.TryGetValue((cell, material), out var s)) return s;
        var def = _sim.World.Materials[_sim.World.Materials.Id(material)];
        // Stronger than where it lies, or a stream of pale sand looks like a beam of light.
        var color = new Color(def.R, def.G, def.B).Darkened(_style.StreamShade);
        color = Color.FromHsv(color.H, Mathf.Min(color.S * 1.35f, 1), color.V);
        var paint = new ShaderMaterial { Shader = _streamCode ??= new Shader { Code = StreamShader } };
        paint.SetShaderParameter("colour", color);
        var node = new MeshInstance3D { Mesh = new CylinderMesh { TopRadius = 0.2f, BottomRadius = 0.2f, Height = 1, RadialSegments = 14, Rings = 8, CapTop = false, CapBottom = false, Material = paint } };
        IsoCamera.IgnoreHeight(node);
        AddChild(node);
        return _streams[(cell, material)] = new Stream { Node = node, Paint = paint, Color = color };
    }

    private void MoveStreams(float dt)
    {
        if (_streams.Count == 0) return;
        List<(Int3, string)>? over = null;
        foreach (var (key, s) in _streams)
        {
            s.Strength = _snap ? s.On ? 1 : 0 : Mathf.MoveToward(s.Strength, s.On ? 1 : 0, dt / 0.35f);
            if (s.Strength <= 0) { (over ??= new()).Add(key); continue; }
            var c = key.Cell;
            float top = c.Y + 0.98f, foot = Foot(c);
            // From above the cut one would not see where it comes from; so it begins at the edge of what is shown.
            while (_view?.IsHidden(c) == true && top - 1 > foot) (c, top) = (c + Int3.Down, top - 1);
            s.Node.Visible = InSight(c) && top - foot > 0.05f;
            if (!s.Node.Visible) continue;
            s.Node.Transform = new Transform3D(Basis.FromScale(new Vector3(1, top - foot, 1)), new Vector3(c.X + 0.5f, (top + foot) / 2, c.Z + 0.5f));
            s.Paint.SetShaderParameter("strength", s.Strength);
            s.Paint.SetShaderParameter("height", top - foot);
            if ((s.Puff -= dt) > 0) continue;
            s.Puff = 0.09f;
            _puffs.Add(new Vector3(c.X + 0.5f + (GD.Randf() - 0.5f) * 0.6f, foot + 0.1f, c.Z + 0.5f + (GD.Randf() - 0.5f) * 0.6f), s.Color.Lightened(0.08f) with { A = 0.6f }, 0.5f, 0.45f, 1.2f);
        }
        if (over == null) return;
        foreach (var key in over)
        {
            _streams[key].Node.QueueFree();
            _streams.Remove(key);
        }
    }

    /// <summary>The height of what a stream falls onto: ground, or what lies there already.</summary>
    private float Foot(Int3 c)
    {
        var world = _sim.World;
        for (int i = 0; i < 40; i++, c += Int3.Down)
        {
            if (world.GetFill(c).Amt is var amount and > 0) return c.Y + amount / 255f;
            if (world.GetFace(c, Axis.Y) != MaterialTable.Air || world.GetSolid(c + Int3.Down) != MaterialTable.Air) return Nav.FeetHeight(world, c);
        }
        return c.Y;
    }
}
