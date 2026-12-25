using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Sim;

/// <summary>
/// Shows what is on its way between cells: the bodies of lifts, platforms and vehicles (<see cref="MoverSim"/>) with the snow on
/// their decks, the things they carry or push, and things that fall (<see cref="FallSim"/>).
/// <c>AddChild(MoverView.Create(sim, worldView, entityView))</c>, and <see cref="Under"/> for each <see cref="AgentView.Carrier"/>.
///
/// At a stop a body is part of the world and drawn with it. For the way it is written into a little world of its own, at
/// the cells it counts as being in, and drawn from that by the same mesher and under the same cutaway: so it looks the same
/// standing and moving. The picture changes over from one to the other only when the meshes of the world have caught up.
/// </summary>
public sealed partial class MoverView : Node3D
{
    /// <summary>If the meshes of the world take longer than this many seconds, the body is shown all the same.</summary>
    private const double Patience = 0.5;

    /// <summary>
    /// A deck that glides over ground of its own height would flicker with it. The mesher settles that for what stands in
    /// the world; a body on its way is drawn this many metres higher, which nobody sees.
    /// </summary>
    private const float Clearance = 0.008f;

    private sealed class Body
    {
        public required Mover Mover;
        public required Node3D Node;
        public readonly Node3D Structure = new(), Fill = new();
        /// <summary>The body alone, at <see cref="At"/>.</summary>
        public World Shape = null!;
        public Int3 At, MeshAt;
        /// <summary>Where it was when first drawn. Its grain is reckoned from there, so that it does not slip when the mesh is made anew on the way.</summary>
        public Int3? Home;
        public int Version;
        public Cutaway Cut;
        /// <summary>Set while the picture changes over: the cells where the world has to be drawn anew, what of it, and since when.</summary>
        public (Int3 Min, Int3 Max) Around;
        public DirtyKind Waiting;
        public double Since;
        /// <summary>For the dust: where it was a frame ago, if it was shown then, and how long until the next puff.</summary>
        public Vector3 WasAt;
        public bool Scraped;
        public float Puff;
        public bool Arrived;
    }

    private Simulation _sim = null!;
    private WorldView _view = null!;
    private EntityView? _things;
    private readonly Dictionary<int, Body> _bodies = new();
    private readonly List<int> _gone = new(), _falling = new();
    private readonly List<(int Id, Mover Mover)> _carried = new();
    private readonly List<EntityView.Displaced> _displaced = new();
    private bool _reloaded;

    /// <summary>Is something in this cell to be seen? For fog of war: <c>movers.Shows = fog.InView</c>. A body is drawn if one of its cells is in view. Null shows all.</summary>
    public Func<Int3, bool>? Shows { get; set; }

    /// <summary>Bodies on their way now, and for measuring the time spent here.</summary>
    public int BodyCount => _bodies.Count;
    public double LastFrameMs { get; private set; }
    public double WorstFrameMs { get; private set; }

    /// <param name="things">Draws the entities; null if the game has none.</param>
    public static MoverView Create(Simulation sim, WorldView view, EntityView? things = null)
    {
        // After the meshes of the world, before the things.
        var movers = new MoverView { Name = "MoverView", _sim = sim, _view = view, _things = things, ProcessPriority = 5 };
        sim.World.Reloaded += movers.OnReloaded;
        sim.Movers.Departed += movers.OnChangesOver;
        sim.Movers.Arrived += movers.OnChangesOver;
        return movers;
    }

    public override void _ExitTree()
    {
        _sim.World.Reloaded -= OnReloaded;
        _sim.Movers.Departed -= OnChangesOver;
        _sim.Movers.Arrived -= OnChangesOver;
    }

    // Only so that the world is drawn anew in this very frame; the picture itself follows from the state.
    private void OnChangesOver(Mover m, string stop)
    {
        var (min, max) = Box(m, m.Origin);
        _view.Hurry(min, max);
    }

    private void OnReloaded() => _reloaded = true;

    /// <summary>The mover an agent rides on, at a stop or on the way: for <see cref="AgentView.Carrier"/>.</summary>
    public Mover? Under(Agent agent) => _sim.Movers.Count == 0 ? null : _sim.Movers.MoverUnder(agent);

    public override void _Process(double delta)
    {
        long start = Stopwatch.GetTimestamp();
        if (_reloaded)
        {
            _reloaded = false;
            foreach (var body in _bodies.Values) body.Node.QueueFree();
            _bodies.Clear();
        }
        if (_sim.Movers.Count > 0 || _bodies.Count > 0) ShowBodies((float)delta);
        ShowThings();
        LastFrameMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        WorstFrameMs = Math.Max(WorstFrameMs, LastFrameMs);
    }

    private void ShowBodies(float dt)
    {
        var movers = _sim.Movers;
        foreach (var m in movers.All)
        {
            bool known = _bodies.TryGetValue(m.Id, out var body);
            if (m.InGrid)
            {
                if (known) Arrive(body!);
                continue;
            }
            if (!known || body!.Arrived)
            {
                if (known) body!.Node.QueueFree();
                body = new Body { Mover = m, Node = new Node3D { Name = $"{m.Name}_{m.Id}" }, Version = -1, Since = _view.Now };
                IsoCamera.IgnoreHeight(body.Node);
                body.Node.AddChild(body.Structure);
                body.Node.AddChild(body.Fill);
                AddChild(body.Node);
                _bodies[m.Id] = body;
                Write(body);
                (body.Around, body.Waiting) = (Box(m, body.At), DirtyKind.All);
            }
            else if (body.At != m.Origin || body.Version != m.Version) Write(body);

            Draw(body);
            Put(body);
            CatchUp(body);
            body.Structure.Visible = (body.Waiting & DirtyKind.Structure) == 0;
            body.Fill.Visible = (body.Waiting & DirtyKind.Fill) == 0;
            body.Node.Visible = InView(body);
            Scrape(body, dt);
        }

        _gone.Clear();
        foreach (var (id, body) in _bodies)
            if (body.Mover != movers.Get(id) || body.Arrived && body.Waiting == DirtyKind.None) _gone.Add(id);
        foreach (int id in _gone)
        {
            _bodies[id].Node.QueueFree();
            _bodies.Remove(id);
        }
    }

    /// <summary>It stands in the grid again. The moving picture stays in its place until the world shows it there.</summary>
    private void Arrive(Body body)
    {
        var m = body.Mover;
        if (!body.Arrived)
        {
            body.Arrived = true;
            body.Since = _view.Now;
            body.At = m.Origin;
            (body.Around, body.Waiting) = (Box(m, body.At), DirtyKind.All);
        }
        Put(body);
        CatchUp(body);
    }

    /// <summary>Dust at the foot of heavy things that scrape along: its colour. Null, as from the start, for none; lifts and wagons raise none.</summary>
    public Color? Dust { get; set; }

    /// <summary>A puff now and then at the lowest edge in front of a body, for as long as it moves.</summary>
    private void Scrape(Body body, float dt)
    {
        var at = new Vector3((float)body.Mover.X, (float)body.Mover.Y, (float)body.Mover.Z);
        var way = at - body.WasAt;
        bool known = body.Scraped;
        (body.WasAt, body.Scraped) = (at, true);
        if (Dust is not { } color || !known || !body.Node.Visible || way.LengthSquared() < 1e-9f) return;
        if ((body.Puff -= dt) > 0) return;
        var cells = body.Mover.Body.Cells;
        if (cells.Count == 0) return;
        body.Puff = Mathf.Clamp(0.16f / cells.Count, 0.012f, 0.05f);
        int low = int.MaxValue;
        foreach (var c in cells) low = Math.Min(low, c.Offset.Y);
        var cell = cells[GD.RandRange(0, cells.Count - 1)].Offset;
        var flat = new Vector3(way.X, 0, way.Z);
        var foot = new Vector3((float)body.Mover.X + cell.X + 0.5f, (float)body.Mover.Y + low + 0.05f, (float)body.Mover.Z + cell.Z + 0.5f);
        foot += flat.LengthSquared() > 1e-9f ? flat.Normalized() * 0.55f : new Vector3(GD.Randf() - 0.5f, 0, GD.Randf() - 0.5f);
        _puffs ??= AddPuffs();
        _puffs.Add(foot + new Vector3(GD.Randf() - 0.5f, 0, GD.Randf() - 0.5f) * 0.4f, color, 0.42f, 0.45f, 1.3f);
    }

    private SoftPuffs? _puffs;

    private SoftPuffs AddPuffs()
    {
        var puffs = SoftPuffs.Create(160);
        AddChild(puffs);
        return puffs;
    }

    private static void Put(Body body)
    {
        var m = body.Mover;
        body.Node.Position = new Vector3((float)(m.X - body.MeshAt.X), (float)(m.Y - body.MeshAt.Y) + Clearance, (float)(m.Z - body.MeshAt.Z));
    }

    private void CatchUp(Body body)
    {
        if (body.Waiting == DirtyKind.None) return;
        var (min, max) = body.Around;
        foreach (var kind in Kinds)
            if (_view.Now - body.Since > Patience || _view.IsCurrent(min, max, body.Since, kind)) body.Waiting &= ~kind;
        if (body.Waiting != DirtyKind.None) _view.Hurry(min, max);
    }

    private static readonly DirtyKind[] Kinds = { DirtyKind.Structure, DirtyKind.Fill };

    private static (Int3 Min, Int3 Max) Box(Mover m, Int3 at)
    {
        Int3 min = new(int.MaxValue, int.MaxValue, int.MaxValue), max = new(int.MinValue, int.MinValue, int.MinValue);
        foreach (var c in m.Body.Cells) Take(c.Offset);
        foreach (var f in m.Body.Faces) Take(f.Offset);
        // Corner posts of walls, and the snow on the deck, reach into the next cells.
        return (at + min, at + max + new Int3(1, 1, 1));

        void Take(Int3 c)
        {
            min = new(Math.Min(min.X, c.X), Math.Min(min.Y, c.Y), Math.Min(min.Z, c.Z));
            max = new(Math.Max(max.X, c.X), Math.Max(max.Y, c.Y), Math.Max(max.Z, c.Z));
        }
    }

    /// <summary>Writes the body, as far as it is whole, and what lies on it into its own little world.</summary>
    private void Write(Body body)
    {
        var m = body.Mover;
        var shape = new World(_sim.World.Materials, _sim.World.EntityDefs);
        var at = m.Origin;
        for (int i = 0; i < m.Body.Cells.Count; i++)
            if (!m.CellBroken(i)) shape.SetSolid(at + m.Body.Cells[i].Offset, m.Body.Cells[i].Material, m.Body.Cells[i].Shape);
        for (int i = 0; i < m.Body.Faces.Count; i++)
            if (!m.FaceBroken(i)) shape.SetFace(at + m.Body.Faces[i].Offset, m.Body.Faces[i].Axis, m.Body.Faces[i].Material);
        foreach (var (offset, material, amount) in m.CarriedFill) shape.SetFill(at + offset, material, amount);
        bool redraw = body.Version != m.Version;
        (body.Shape, body.At, body.Version) = (shape, at, m.Version);
        if (redraw) Mesh(body, CutFor(body));
    }

    /// <summary>The cutaway, or none if it is all elsewhere: then the mesh can stay as it is wherever the body goes.</summary>
    private Cutaway CutFor(Body body)
    {
        var cut = _view.Cut;
        if (cut.Area is not { } area || cut.Front != null) return cut;
        var (min, max) = Box(body.Mover, body.At);
        return area.MinX > max.X || area.MaxX + 1 < min.X || area.MinZ > max.Z || area.MaxZ + 1 < min.Z ? Cutaway.None : cut;
    }

    private void Draw(Body body)
    {
        if (body.Cut == Cutaway.None && _view.Cut == Cutaway.None) return;
        var cut = CutFor(body);
        if (cut != body.Cut || cut != Cutaway.None && body.MeshAt != body.At) Mesh(body, cut);
    }

    private void Mesh(Body body, Cutaway cut)
    {
        (body.Cut, body.MeshAt) = (cut, body.At);
        var home = body.Home ??= body.At;
        var gone = new Vector3(body.At.X - home.X, body.At.Y - home.Y, body.At.Z - home.Z);
        foreach (var part in new[] { body.Structure, body.Fill })
            foreach (var child in part.GetChildren()) child.QueueFree();
        foreach (var cc in body.Shape.Chunks.Keys)
        {
            Add(body.Structure, ChunkMesher.BuildStructure(body.Shape, cc, cut));
            if (body.Mover.CarriedFill.Count > 0) Add(body.Fill, ChunkMesher.BuildFill(body.Shape, cc, cut), loose: true);
        }

        void Add(Node3D part, MeshData data, bool loose = false)
        {
            if (_view.MeshOf(data, loose) is not { } mesh) return;
            var shown = new MeshInstance3D { Mesh = mesh };
            part.AddChild(shown);
            shown.SetInstanceShaderParameter("gone", gone);
        }
    }

    private bool InView(Body body)
    {
        if (Shows == null) return true;
        foreach (var c in body.Mover.Body.Cells) if (Shows(body.At + c.Offset)) return true;
        foreach (var f in body.Mover.Body.Faces) if (Shows(body.At + f.Offset)) return true;
        return false;
    }

    private void ShowThings()
    {
        if (_things == null) return;
        _displaced.Clear();
        if (_bodies.Count > 0)
        {
            _sim.Movers.ListDisplaced(_carried);
            foreach (var (id, m) in _carried)
                if (_bodies.TryGetValue(m.Id, out var body))
                {
                    var (x, y, z) = m.Displacement;
                    _displaced.Add(new(id, new Vector3((float)x, (float)y, (float)z), body.Shape));
                }
        }
        _sim.Falls.ListFalling(_falling);
        foreach (int id in _falling)
            if (_sim.World.Entities.Get(id) is { } e) _displaced.Add(new(id, new Vector3(0, (float)_sim.Falls.HeightAbove(e), 0), null));
        _things.Displace(_displaced);
    }
}
