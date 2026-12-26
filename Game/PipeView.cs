using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

/// <summary>How a kind of segment is drawn. Sizes in metres.</summary>
/// <param name="Color">With something in it; empty it is paler.</param>
/// <param name="Radius">Of the pipe itself.</param>
public sealed record PipeLook(Color Color, float Radius)
{
    /// <summary>Of the rings where two pieces meet; 0 for none.</summary>
    public float Flange { get; init; } = 0.24f;
    public Color FlangeColor { get; init; } = new(0.23f, 0.25f, 0.28f);
    /// <summary>Discs along it: a radiator, or the bands of a wrapping.</summary>
    public int Rings { get; init; }
    public float RingRadius { get; init; }
    /// <summary>How brightly it glows when it is as hot as steam gets, or a wire under power.</summary>
    public float Glow { get; init; } = 0.35f;
    /// <summary>Lies on the floor, or on top of the block it is hidden in, instead of running through the middle of cells.</summary>
    public bool OnFloor { get; init; }
    /// <summary>Shapes of its own, with their own materials, in place of a round pipe: from the middle of a cell half a metre up along Y, and what sits in the middle where it does not run straight.</summary>
    public Func<(Mesh Arm, Mesh Hub)>? Meshes { get; init; }
    /// <summary>For a shaft: a bearing on the floor half a metre below, for a shaft along X, and a case of gears for where it turns a corner or another joins it. They stand still.</summary>
    public Func<(Mesh Bearing, Mesh Gears)>? Stands { get; init; }
    /// <summary>
    /// For a shaft: the colour of a band wound round it. As it turns the band seems to run along it, always from the engines to whoever takes the power, so that one sees where the
    /// power goes and how fast, even from afar.
    /// </summary>
    public Color? Winding { get; init; }
    /// <summary>It is as big as its cell: a boiler or tank that no machine stands for.</summary>
    public bool Vessel { get; init; }
}

/// <summary>
/// Draws the networks of a world: pipes, shafts and wires, from <see cref="NetworkSim.Segments"/> and the state of each network alone, so it is right at
/// once after a load. What is empty is pale, what is hot glows, what is frozen is white, what is about to burst throbs red; shafts turn as
/// fast as they do in the simulation (slowed down for the eye), and out of open ends comes what is in them.
///
/// Rebuilt when a pipe or machine changes; otherwise only what a network looks like is looked at, a few times a second.
/// All pieces of a kind are drawn in one go.
/// </summary>
public sealed partial class PipeView : Node3D
{
    /// <summary>By name of the kind; others are drawn by <see cref="Fallback"/>. To be changed before the view is made.</summary>
    public static Dictionary<string, PipeLook> Looks { get; } = new()
    {
        ["water_pipe"] = new(new(0.20f, 0.46f, 0.78f), PlantProps.PipeRadius),
        ["thin_water_pipe"] = new(new(0.30f, 0.60f, 0.86f), 0.08f) { Flange = 0.12f },
        ["steam_pipe"] = new(new(0.80f, 0.44f, 0.24f), PlantProps.PipeRadius) { Glow = 0.55f },
        ["wrapped_steam_pipe"] = new(new(0.93f, 0.88f, 0.76f), 0.215f) { Flange = 0, Rings = 2, RingRadius = 0.228f, FlangeColor = new(0.80f, 0.44f, 0.24f), Glow = 0.06f },
        ["exhaust_pipe"] = new(new(0.34f, 0.42f, 0.40f), 0.30f) { Flange = 0.38f, Glow = 0.05f },
        ["radiator"] = new(new(0.88f, 0.84f, 0.74f), 0.10f) { Flange = 0, Rings = 4, RingRadius = 0.34f, FlangeColor = new(0.88f, 0.84f, 0.74f), Glow = 0.45f },
        ["shaft"] = new(new(0.66f, 0.70f, 0.75f), 0.06f) { Flange = 0.11f, FlangeColor = new(0.76f, 0.15f, 0.11f), Glow = 0 },
        ["wire"] = new(new(0.95f, 0.70f, 0.12f), 0.045f) { Flange = 0, Glow = 0.5f, OnFloor = true },
        ["boiler"] = new(new(0.18f, 0.40f, 0.34f), 0.47f) { Vessel = true },
        ["cornish_boiler"] = new(new(0.18f, 0.40f, 0.34f), 0.47f) { Vessel = true },
        ["lancashire_boiler"] = new(new(0.18f, 0.40f, 0.34f), 0.47f) { Vessel = true },
        ["water_tube_boiler"] = new(new(0.18f, 0.40f, 0.34f), 0.47f) { Vessel = true },
        ["tank"] = new(new(0.20f, 0.42f, 0.66f), 0.47f) { Vessel = true },
    };
    /// <summary>Machines whose models have the shaft in them that runs through their cells, with its cranks; then none is drawn there. By name of their type.</summary>
    public HashSet<string> HaveShafts { get; } = new();
    public static PipeLook Fallback { get; set; } = new(new(0.6f, 0.6f, 0.6f), 0.12f) { Flange = 0.17f };
    public static PipeLook LookOf(string kind) => Looks.GetValueOrDefault(kind) ?? Fallback;

    /// <summary>Turns a second on the screen for each turn a second of the shaft: at full speed the spokes would seem to stand still.</summary>
    public const float SlowMotion = (float)PlantVoices.SlowMotion;

    public static readonly (NetworkSides Side, Int3 Way, NetworkSides Back)[] Ways =
    {
        (NetworkSides.XNeg, new(-1, 0, 0), NetworkSides.XPos), (NetworkSides.XPos, new(1, 0, 0), NetworkSides.XNeg),
        (NetworkSides.YNeg, new(0, -1, 0), NetworkSides.YPos), (NetworkSides.YPos, new(0, 1, 0), NetworkSides.YNeg),
        (NetworkSides.ZNeg, new(0, 0, -1), NetworkSides.ZPos), (NetworkSides.ZPos, new(0, 0, 1), NetworkSides.ZNeg),
    };

    private const string PipeShader = """
        shader_type spatial;
        uniform vec3 glow : source_color = vec3(1.0, 0.36, 0.08);
        varying vec4 how; // heat, frost, filled, danger
        void vertex() { how = INSTANCE_CUSTOM; }
        void fragment() {
            vec3 own = COLOR.rgb;
            float grey = dot(own, vec3(0.3, 0.6, 0.1));
            vec3 c = mix(mix(vec3(grey), vec3(0.42), 0.35), own, 0.25 + 0.75 * how.z);
            c = mix(c, vec3(0.86, 0.93, 1.0), how.y * 0.85);
            float beat = how.w * (0.55 + 0.45 * sin(TIME * 9.0));
            ALBEDO = mix(c, vec3(0.9, 0.05, 0.02), beat * 0.7);
            ROUGHNESS = mix(0.42, 0.9, how.y);
            METALLIC = 0.15;
            EMISSION = glow * how.x + vec3(1.0, 0.08, 0.02) * beat * 0.5;
        }
        """;
    private static Shader? _code;

    private sealed class Batch
    {
        public required MultiMesh Mesh;
        public required MultiMeshInstance3D Node;
        public required PipeLook Look;
        public readonly List<(Transform3D Place, int Net, Vector3 Axis)> Pieces = new();
        public bool Turns;
    }

    private readonly record struct Piece(Int3 Cell, ushort Kind, int Net, Vector3 At);

    private Simulation _sim = null!;
    private WorldView? _view;
    private SoftPuffs _puffs = null!;
    private readonly Dictionary<(string Kind, int Part), Batch> _batches = new();
    private readonly List<Piece> _pieces = new();
    private readonly List<(Vector3 At, Vector3 Way, int Net, bool Water)> _leaks = new();
    private readonly Dictionary<int, Color> _shown = new();
    private readonly Dictionary<int, float> _angles = new();
    private readonly HashSet<int> _turned = new();
    private int _revision = -1, _machines;
    private Cutaway _cut = Cutaway.None;
    private double _look, _leak;

    /// <param name="puffs">Where steam and drops from open ends are drawn.</param>
    /// <param name="looks">How this one draws some kinds instead of as in <see cref="Looks"/>, so that a game with a look of its own changes nothing for the others.</param>
    public static PipeView Create(Simulation sim, WorldView? view, SoftPuffs puffs, IReadOnlyDictionary<string, PipeLook>? looks = null)
    {
        sim.Networks.LoadPendingState();
        return new PipeView { Name = "Pipes", _sim = sim, _view = view, _puffs = puffs, _own = looks };
    }

    private IReadOnlyDictionary<string, PipeLook>? _own;

    public double LastBuildMs { get; private set; }

    public override void _Process(double delta)
    {
        var nets = _sim.Networks;
        if ((_look -= delta) <= 0)
        {
            _look = 0.2;
            var cut = _view?.Cut ?? Cutaway.None;
            int machines = Machines();
            if (nets.TopologyRevision != _revision || machines != _machines || cut != _cut)
            {
                (_revision, _machines, _cut) = (nets.TopologyRevision, machines, cut);
                ulong start = Time.GetTicksUsec();
                Build();
                LastBuildMs = (Time.GetTicksUsec() - start) / 1000.0;
            }
            Colour();
        }
        Turn((float)delta);
        if ((_leak -= delta) <= 0)
        {
            _leak = 0.09;
            Leak();
        }
    }

    private int Machines()
    {
        var hash = new HashCode();
        foreach (var m in _sim.Machines.All)
            if (m.Entity is { } e) hash.Add((m.Id, e.Cell, e.Rotation, m.Broken));
        return hash.ToHashCode();
    }

    // ---- building ----

    private void Build()
    {
        foreach (var b in _batches.Values) b.Pieces.Clear();
        _pieces.Clear();
        _leaks.Clear();
        _shown.Clear();
        var nets = _sim.Networks;
        var kinds = nets.Catalog.Kinds;
        // The ends that go into machines: a pipe does not know of them.
        var into = new Dictionary<(Int3, ushort), NetworkSides>();
        var driven = new Dictionary<(Int3, ushort), NetworkSides>(); // where a machine turns a shaft, and from which side
        foreach (var m in _sim.Machines.All)
        {
            if (m.Entity is not { } e) continue;
            foreach (var c in _sim.Building.Connections(e))
            {
                if (c.World || !c.Joined) continue;
                if (c.Side == NetworkSides.None)
                {
                    // The shaft begins inside the box of its engine, in a cell that the engine leaves free: nothing to draw towards, but it is this one that turns it.
                    if (c.Role == NetworkPortRole.Output)
                        for (ushort k = 0; k < kinds.Count; k++)
                            if (kinds[k].RatedSpeed > 0 && nets.Catalog.RootOf(k) == k && (kinds[k].Name == c.Kind || kinds[k].Medium == c.Medium) && nets.TryGetSegment(c.Beyond, k, out var begins))
                                driven.TryAdd((c.Beyond, begins.Kind), NetworkSides.None);
                    continue;
                }
                for (ushort k = 0; k < kinds.Count; k++)
                {
                    if (nets.Catalog.RootOf(k) != k || !(kinds[k].Name == c.Kind || kinds[k].Medium == c.Medium || (c.Medium == PlantKit.Heat && kinds[k].Substance != null))) continue;
                    if (!nets.TryGetSegment(c.Beyond, k, out var pipe)) continue;
                    var back = Ways.First(w => w.Side == c.Side).Back;
                    into[(c.Beyond, pipe.Kind)] = into.GetValueOrDefault((c.Beyond, pipe.Kind)) | back;
                    if (kinds[k].RatedSpeed > 0 && c.Role == NetworkPortRole.Output) driven[(c.Beyond, pipe.Kind)] = driven.GetValueOrDefault((c.Beyond, pipe.Kind)) | back;
                }
            }
        }

        var onwards = Onwards(driven, into);
        foreach (var s in nets.Segments)
        {
            var kind = kinds[s.Kind];
            var look = _own?.GetValueOrDefault(kind.Name) ?? LookOf(kind.Name);
            if (look.Vessel && _sim.Entities.At(s.Cell).Any()) continue;
            if (_view?.IsHidden(s.Cell) == true) continue;
            if (kind.RatedSpeed > 0 && HaveShafts.Count > 0 && _sim.Entities.At(s.Cell).Any(e => HaveShafts.Contains(e.Def.Name))) continue;
            var at = Middle(s.Cell, look);
            _pieces.Add(new(s.Cell, s.Kind, s.Network, at));
            if (look.Vessel)
            {
                Add(kind.Name, 1, look, new(Basis.Identity, at), s.Network, default);
                continue;
            }
            var arms = s.Links | s.OpenEnds | into.GetValueOrDefault((s.Cell, s.Kind));
            int count = 0;
            foreach (var (side, way, back) in Ways)
            {
                var dir = new Vector3(way.X, way.Y, way.Z);
                if ((s.OpenEnds & side) != 0) _leaks.Add((at + dir * 0.5f, dir, s.Network, false));
                if ((arms & side) == 0) continue;
                count++;
                if (look.OnFloor)
                {
                    // Cables go straight from one to the next; each is drawn once.
                    if ((side & (NetworkSides.XPos | NetworkSides.YPos | NetworkSides.ZPos)) == 0 && (s.Links & side) != 0) continue;
                    var to = (s.Links & side) != 0 ? Middle(s.Cell + way, look) : at + dir * 0.5f;
                    float along = (to - at).Length();
                    if (along > 0.01f) Add(kind.Name, 0, look, new(new Basis(Turned((to - at) / along)).ScaledLocal(new(1, along * 2, 1)), at), s.Network, default);
                    continue;
                }
                Add(kind.Name, 0, look, new(new Basis(Turned(dir)), at), s.Network, dir.Abs());
                if (look.Winding == null || !onwards.TryGetValue((s.Cell, s.Kind), out var on)) continue;
                bool away = (s.Links & side) != 0 ? (on & side) != 0 : (driven.GetValueOrDefault((s.Cell, s.Kind)) & side) == 0;
                // All shafts turn the same way about their axis; wound to the left the band runs forwards along it, wound to the right backwards.
                bool forwards = away == (way.X + way.Y + way.Z > 0);
                Add(kind.Name, forwards ? 5 : 4, look, new(new Basis(Turned(dir)), at), s.Network, dir.Abs());
            }
            // A straight run needs nothing in the middle.
            bool straight = arms is NetworkSides.AlongX or NetworkSides.AlongY or NetworkSides.AlongZ;
            if (!straight || look.OnFloor) Add(kind.Name, 1, look, new(Basis.Identity, at), s.Network, default);
            if (look.Stands == null) continue;
            bool turns = !straight && count > 1, alongZ = (arms & ~NetworkSides.AlongZ) == NetworkSides.None, upright = (arms & NetworkSides.AlongY) != NetworkSides.None;
            if (turns) Add(kind.Name, 3, look, new(Basis.Identity, at), s.Network, default);
            // A bearing under every second piece, under every case and at an open end.
            if ((turns || !upright && (count == 1 || straight && ((alongZ ? s.Cell.Z : s.Cell.X) & 1) == 0)) && _sim.World.IsFullSolid(s.Cell + Int3.Down) && !_sim.Entities.At(s.Cell).Any())
                Add(kind.Name, 2, look, new(alongZ ? new Basis(Vector3.Up, Mathf.Pi / 2) : Basis.Identity, at), s.Network, default);
        }
        foreach (var batch in _batches.Values)
        {
            batch.Mesh.InstanceCount = 0;
            batch.Mesh.InstanceCount = batch.Pieces.Count;
            batch.Node.Visible = batch.Pieces.Count > 0;
            for (int i = 0; i < batch.Pieces.Count; i++) batch.Mesh.SetInstanceTransform(i, batch.Pieces[i].Place);
        }
    }

    /// <summary>
    /// Through which sides the power leaves each piece of shaft for the next. Where all engines are on one side of a joint, or all that take power on the other, there is only
    /// one answer. Else it comes from the side that has more engines for its takers, as if all engines were as strong and all takers as hungry; and a ring is cut open somewhere.
    /// Shafts that nothing turns are left out.
    /// </summary>
    private Dictionary<(Int3, ushort), NetworkSides> Onwards(Dictionary<(Int3, ushort), NetworkSides> driven, Dictionary<(Int3, ushort), NetworkSides> into)
    {
        var on = new Dictionary<(Int3, ushort), NetworkSides>();
        foreach (var root in driven.Keys)
        {
            if (on.ContainsKey(root)) continue;
            // Outwards from one engine, then back again, counting what lies behind each joint.
            var order = new List<((Int3 Cell, ushort Kind) At, (Int3, ushort) From, NetworkSides Out, NetworkSides Back)> { (root, root, default, default) };
            on[root] = default;
            for (int i = 0; i < order.Count; i++)
            {
                var at = order[i].At;
                if (!_sim.Networks.TryGetSegment(at.Cell, at.Kind, out var s)) continue;
                foreach (var (side, way, back) in Ways)
                {
                    if ((s.Links & side) == 0 || order[i].Back == side) continue;
                    var next = (at.Cell + way, at.Kind);
                    if (on.TryAdd(next, default)) order.Add((next, at, side, back));
                    else if ((on[next] & back) == 0) on[at] |= side; // a ring closes here
                }
            }
            var behind = order.ToDictionary(o => o.At, o => (Engines: driven.ContainsKey(o.At) ? 1 : 0, Takers: (into.GetValueOrDefault(o.At) & ~driven.GetValueOrDefault(o.At)) != 0 ? 1 : 0));
            int engines = behind.Values.Sum(b => b.Engines), takers = behind.Values.Sum(b => b.Takers);
            for (int i = order.Count - 1; i > 0; i--)
            {
                var (at, from, way, back) = order[i];
                var b = behind[at];
                if (b.Engines * takers > b.Takers * engines || b.Engines > 0 && b.Takers == 0) on[at] |= back;
                else on[from] |= way;
                behind[from] = (behind[from].Engines + b.Engines, behind[from].Takers + b.Takers);
            }
        }
        return on;
    }

    private static Quaternion Turned(Vector3 way) => way.Dot(Vector3.Up) < -0.999f ? new Quaternion(Vector3.Right, Mathf.Pi) : new Quaternion(Vector3.Up, way);

    /// <summary>Where a segment is drawn: the middle of its cell, or on the floor for wires.</summary>
    private Vector3 Middle(Int3 cell, PipeLook look)
    {
        float y = 0.5f;
        if (look.OnFloor) y = _sim.World.IsFullSolid(cell) ? 1.045f : _sim.World.IsFullSolid(cell + Int3.Down) ? 0.09f : 0.5f;
        return new Vector3(cell.X + 0.5f, cell.Y + y, cell.Z + 0.5f);
    }

    private void Add(string kind, int part, PipeLook look, Transform3D place, int net, Vector3 axis)
    {
        if (!_batches.TryGetValue((kind, part), out var batch))
        {
            var paint = new ShaderMaterial { Shader = _code ??= new Shader { Code = PipeShader } };
            if (look.OnFloor) paint.SetShaderParameter("glow", new Color(1f, 0.80f, 0.20f));
            var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = part > 3 ? WindingMesh(look, paint, right: part == 4) : part > 1 ? part == 2 ? look.Stands!().Bearing : look.Stands!().Gears : look.Meshes?.Invoke() is { } own ? part == 0 ? own.Arm : own.Hub : part == 0 ? ArmMesh(look, paint) : HubMesh(look, paint) };
            var node = new MultiMeshInstance3D { Name = $"{kind}_{(part switch { 0 => "arms", 1 => "hubs", 2 => "bearings", 3 => "gears", _ => "winding" + part })}", Multimesh = multi };
            AddChild(node);
            _batches[(kind, part)] = batch = new Batch { Mesh = multi, Node = node, Look = look, Turns = (part is < 2 or > 3) && _sim.Networks.Catalog.Kinds[_sim.Networks.Catalog.KindId(kind)].RatedSpeed > 0 };
        }
        batch.Pieces.Add((place, net, axis));
    }

    // ---- looking at the networks ----

    private void Colour()
    {
        var nets = _sim.Networks;
        var how = new Dictionary<int, (Color Now, bool Changed)>();
        foreach (var batch in _batches.Values)
            for (int i = 0; i < batch.Pieces.Count; i++)
            {
                int net = batch.Pieces[i].Net;
                if (!how.TryGetValue(net, out var h))
                {
                    var now = Look(nets, net, batch.Look);
                    h = how[net] = (now, !_shown.TryGetValue(net, out var was) || !was.IsEqualApprox(now));
                }
                if (h.Changed) batch.Mesh.SetInstanceCustomData(i, h.Now with { R = h.Now.R * batch.Look.Glow });
            }
        foreach (var (net, h) in how) _shown[net] = h.Now;
    }

    private static Color Look(NetworkSim nets, int net, PipeLook look)
    {
        if (!nets.TryGetNetwork(net, out var stats) || !nets.TryGetState(net, out var state)) return new(0, 0, 0, 0);
        var kind = nets.Catalog.Kinds[stats.Kind];
        static float Step(float v) => Mathf.Round(Mathf.Clamp(v, 0, 1) * 24) / 24; // so that nothing is sent for a change nobody sees
        // What holds a vacuum is at work when there is next to nothing in it, and only then: it is not to look like an empty pipe.
        bool sucks = kind.HoldsVacuum && state.Pressure < -20;
        if (kind.Substance != null)
            return new(Step((state.Celsius - 85) / 110), Step(state.Ice / 700f), Step(sucks ? 1 : state.Liquid + state.Gas == 0 ? 0 : 0.35f + Math.Max(state.Level / 400f, state.Pressure / 200f)), state.Creaking ? 1 : 0);
        // A shaft with a band pales as it comes to a stand: at rest the band means nothing, and it is to wake up with the first steam.
        if (kind.RatedSpeed > 0) return new(0, 0, look.Winding == null ? 1 : Step(state.Speed / 90f), state.Creaking ? 1 : 0);
        bool live = stats.Delivered > 0 || stats.Offered > 0;
        return new(live ? 1 : 0, 0, live ? 1 : 0.45f, 0);
    }

    private void Turn(float dt)
    {
        _turned.Clear();
        foreach (var batch in _batches.Values)
        {
            if (!batch.Turns || batch.Pieces.Count == 0) continue;
            // The arms and the hubs of one shaft are two batches and turn as one.
            foreach (int net in batch.Pieces.Select(p => p.Net).Distinct())
                if (_turned.Add(net) && _sim.Networks.TryGetState(net, out var state))
                    _angles[net] = (_angles.GetValueOrDefault(net) + state.Speed / 60f * SlowMotion * Mathf.Tau * dt * Pace) % Mathf.Tau;
            for (int i = 0; i < batch.Pieces.Count; i++)
            {
                var (place, net, axis) = batch.Pieces[i];
                if (axis != default) batch.Mesh.SetInstanceTransform(i, new(new Basis(axis, _angles.GetValueOrDefault(net)) * place.Basis, place.Origin));
            }
        }
    }

    /// <summary>How far the shaft in a cell has turned, for wheels that sit on it. Null if there is none.</summary>
    public float? AngleAt(Int3 cell)
    {
        foreach (var kind in _sim.Networks.Catalog.Kinds)
            if (kind.RatedSpeed > 0 && _sim.Networks.NetworkAt(cell, _sim.Networks.Catalog.KindId(kind.Name)) is >= 0 and var net) return _angles.GetValueOrDefault(net);
        return null;
    }

    /// <summary>How fast the simulation goes compared with the clock: 0 while it is paused.</summary>
    public float Pace { get; set; } = 1;

    private void Leak()
    {
        if (Pace <= 0) return;
        foreach (var (at, way, net, _) in _leaks)
        {
            if (!_sim.Networks.TryGetState(net, out var state) || state.Liquid + state.Gas == 0) continue;
            if (state.Gas > state.Liquid && state.Pressure > 3) _puffs.Add(at + way * 0.3f, new Color(0.95f, 0.96f, 0.98f, 0.55f), 0.35f + 0.5f * Mathf.Min(state.Pressure / 600f, 1), 0.5f, 1.3f);
            else if (state.Liquid > 0) _puffs.Add(at + way * 0.1f, new Color(0.40f, 0.66f, 0.95f, 0.8f), 0.13f, -0.45f, 0.45f);
        }
    }

    // ---- pointing ----

    /// <summary>The piece a ray meets first, no farther than <paramref name="reach"/>. For pipes a cursor points at.</summary>
    public (Int3 Cell, ushort Kind)? Pick(Vector3 from, Vector3 along, float reach, out float distance)
    {
        (Int3, ushort)? best = null;
        distance = reach;
        foreach (var p in _pieces)
        {
            float far = (p.At - from).Dot(along);
            if (far < distance && (from + along * far - p.At).LengthSquared() < 0.30f * 0.30f) (best, distance) = ((p.Cell, p.Kind), far);
        }
        return best;
    }

    // ---- shapes ----

    private static void Tube(SurfaceTool tool, Color color, float from, float to, float radius, int sides = 16, Color? stripe = null)
    {
        color = color.SrgbToLinear();
        for (int i = 0; i < sides; i++)
        {
            var (a, b) = (Vector3.Right.Rotated(Vector3.Up, i * Mathf.Tau / sides), Vector3.Right.Rotated(Vector3.Up, (i + 1) * Mathf.Tau / sides));
            tool.SetColor(stripe is { } s && i % 4 == 0 ? s.SrgbToLinear() : color);
            void Point(Vector3 normal, Vector3 at) { tool.SetNormal(normal); tool.AddVertex(at); }
            Vector3 low = Vector3.Up * from, high = Vector3.Up * to;
            Point(a, a * radius + low); Point(a, a * radius + high); Point(b, b * radius + high);
            Point(a, a * radius + low); Point(b, b * radius + high); Point(b, b * radius + low);
            Point(Vector3.Up, high); Point(Vector3.Up, b * radius + high); Point(Vector3.Up, a * radius + high);
            Point(Vector3.Down, low); Point(Vector3.Down, a * radius + low); Point(Vector3.Down, b * radius + low);
        }
    }

    /// <summary>Half a cell of it, from the middle upwards.</summary>
    public static Mesh ArmMesh(PipeLook look, Material paint)
    {
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        bool shaft = look.Glow == 0 && !look.OnFloor && look.Winding == null; // stripes show that it turns; a band does so itself
        Tube(tool, look.Color, 0, 0.5f, look.Radius, look.OnFloor ? 8 : 16, shaft ? new Color(0.25f, 0.27f, 0.30f) : null);
        if (look.Flange > 0) Tube(tool, look.FlangeColor, 0.455f, 0.5f, look.Flange, 16, shaft ? new Color(0.94f, 0.91f, 0.82f) : null);
        for (int i = 0; i < look.Rings; i++)
        {
            float y = (i + 0.5f) / look.Rings * 0.5f;
            Tube(tool, look.FlangeColor, y - 0.022f, y + 0.022f, look.RingRadius);
        }
        var mesh = tool.Commit();
        mesh.SurfaceSetMaterial(0, paint);
        return mesh;
    }

    /// <summary>Two bands round half a cell of shaft, once round on the way; two, so that they meet those of the next piece whichever way up it lies.</summary>
    private static Mesh WindingMesh(PipeLook look, Material paint, bool right)
    {
        const int steps = 20;
        const float wide = 0.11f;
        var tool = new SurfaceTool();
        tool.Begin(Mesh.PrimitiveType.Triangles);
        tool.SetColor(look.Winding!.Value.SrgbToLinear());
        float radius = look.Radius + 0.004f;
        for (int band = 0; band < 2; band++)
            for (int i = 0; i < steps; i++)
            {
                (Vector3 Normal, Vector3 At) On(int step, float up)
                {
                    float share = (float)step / steps;
                    var way = Vector3.Right.Rotated(Vector3.Up, (right ? 1 : -1) * share * Mathf.Tau + band * Mathf.Pi);
                    return (way, way * radius + Vector3.Up * Mathf.Clamp(share * 0.5f + up, 0, 0.5f));
                }
                var corners = new[] { On(i, -wide / 2), On(i, wide / 2), On(i + 1, wide / 2), On(i + 1, -wide / 2) };
                foreach (int c in right ? new[] { 0, 1, 2, 0, 2, 3 } : new[] { 0, 2, 1, 0, 3, 2 })
                {
                    tool.SetNormal(corners[c].Normal);
                    tool.AddVertex(corners[c].At);
                }
            }
        var mesh = tool.Commit();
        mesh.SurfaceSetMaterial(0, paint);
        return mesh;
    }

    private static Mesh HubMesh(PipeLook look, Material paint)
    {
        Mesh shape = look.Vessel ? new BoxMesh { Size = Vector3.One * look.Radius * 2 }
            : new SphereMesh { Radius = look.Radius * 1.12f, Height = look.Radius * 2.24f, RadialSegments = 16, Rings = 8 };
        using var arrays = shape is PrimitiveMesh p ? p.GetMeshArrays() : shape.SurfaceGetArrays(0);
        var colors = new Color[arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length];
        Array.Fill(colors, look.Color.SrgbToLinear());
        arrays.Put(Mesh.ArrayType.Color, colors);
        var mesh = new ArrayMesh();
        mesh.AddTriangles(arrays);
        mesh.SurfaceSetMaterial(0, paint);
        return mesh;
    }
}
