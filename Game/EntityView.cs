using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using Sim;

/// <summary>
/// Shows the entities of a world: one node each, in step with the store and with the cutaway of the
/// <see cref="WorldView"/>. What they look like comes from <see cref="EntityModels"/>. What is shown follows from the state
/// of the world alone, so it is right at once after loading a save; only the way there is animated.
///
/// Where a building is cut open, whatever stands in a hidden part of it is hidden too. Doors and windows in a lowered
/// wall are lowered with it. Things mounted on such a wall go with it, unless they can be used: those keep a narrow piece
/// of wall behind them.
/// </summary>
public partial class EntityView : Node3D
{
    /// <summary>Everything is looked at again once in this many frames, for changes that no event of the store tells: walls, snow.</summary>
    private const int CheckEvery = 16;
    /// <summary>How long something takes from the ground to the hand and back.</summary>
    private const float FlySeconds = 0.28f;
    /// <summary>Small things can be clicked this far beside them.</summary>
    private const float PickMargin = 0.16f;

    private sealed class Shown
    {
        public int Id;
        public EntityModel Model = null!;
        public EntityShape Shape = null!;
        public Node3D Root = null!;
        public Node3D Body = null!;
        /// <summary>Stays on when a wall lamp is hidden together with its wall.</summary>
        public Node3D? Light;
        public Node3D?[] Parts = Array.Empty<Node3D?>();
        public float[] Values = Array.Empty<float>(), Speeds = Array.Empty<float>(), Goals = Array.Empty<float>();
        public bool Moving, Held, Visible;
        public Aabb Bounds;
        public readonly List<(MeshInstance3D Node, Mesh Mesh)> Meshes = new();
        public MeshInstance3D? Pier;
        public (float, float, float, ushort) PierShape;
        /// <summary>Where it stands in the world, and where it set out from if it is still on its way (<see cref="Fly"/> below 1).</summary>
        public Transform3D Place, FlyFrom;
        public float Fly = 1;
        public EntityPlacement Placement;
        /// <summary>How far it is from its cells at the moment, and what it is on there, see <see cref="Displace"/>.</summary>
        public Vector3 Shift;
        public World? On;
        public bool Shifted;
    }

    /// <summary>Something that is not to be drawn in its cells but a little away from them.</summary>
    /// <param name="On">What it stands on or hangs on, at the same cells, if that is not in the world itself: the body of a lift on its way.</param>
    public readonly record struct Displaced(int Id, Vector3 Shift, World? On);

    private readonly List<Shown> _shifted = new();
    /// <summary>What the thing being looked at stands or hangs on.</summary>
    private World _ground = null!;

    /// <summary>All things that are somewhere else than in their cells now, for this frame; <see cref="MoverView"/> says so in each.</summary>
    public void Displace(List<Displaced> things)
    {
        if (things.Count == 0 && _shifted.Count == 0) return;
        foreach (var s in _shifted) s.Shifted = false;
        int before = _shifted.Count;
        foreach (var (id, shift, on) in things)
        {
            if (!_shown.TryGetValue(id, out var s)) continue;
            if (s.On != on) _changed.Add(id);
            (s.Shift, s.On, s.Shifted) = (shift, on, true);
            _shifted.Add(s);
        }
        for (int i = 0; i < before; i++)
            if (_shifted[i] is { Shifted: false } s && _shown.GetValueOrDefault(s.Id) == s) // not gone in the meantime
            {
                (s.Shift, s.On) = (default, null);
                if (s is { Held: false, Fly: >= 1 }) s.Root.Transform = s.Place;
                _changed.Add(s.Id);
            }
        _shifted.RemoveRange(0, before);
    }

    private World _world = null!;
    private EntityStore _store = null!;
    private WorldView? _view;
    private Func<int, Node3D?>? _handOf;
    private readonly Dictionary<int, Shown> _shown = new();
    private readonly List<Shown> _list = new();
    private readonly HashSet<int> _changed = new();
    private readonly List<int> _work = new();
    private readonly Dictionary<EntityShape, Node3D> _built = new();
    private readonly Dictionary<Mesh, TriangleMesh> _triangles = new();
    private bool _reset = true;
    private int _next;
    private Cutaway _cut = Cutaway.None;
    private int? _highlight;
    private ShaderMaterial _outline = null!;
    private readonly Dictionary<Material, Material> _covered = new();

    /// <summary>What the types look like. Changing entries has an effect on models not built yet; see <see cref="Rebuild"/>.</summary>
    public EntityModels Models { get; private set; } = null!;

    /// <summary>Says no for what is not to be drawn, such as things out of sight; null shows all. A changed answer takes effect within <see cref="CheckEvery"/> frames.</summary>
    public Func<Entity, bool>? Shows { get; set; }

    public int Count => _list.Count;

    /// <summary>The node that shows an entity now, for effects on it, or null. Do not keep it: it may be another one after a load or a change.</summary>
    public Node3D? NodeOf(int id) => _shown.TryGetValue(id, out var s) ? s.Root : null;

    /// <summary>
    /// Hands over the node of an entity while all its moving parts stand at 0, as they do when it is shut and off, for whoever has to
    /// know which way a part faces then. Nothing of that is seen: they are back where they were when this returns.
    /// </summary>
    public void AtRest(int id, Action<Node3D> look)
    {
        if (!_shown.TryGetValue(id, out var s)) return;
        bool moved = false;
        for (int i = 0; i < s.Values.Length; i++)
        {
            if (s.Values[i] == 0 || s.Parts[i] is not { } part) continue;
            s.Model.Motions[i].Pose(part, 0, s.Shape);
            moved = true;
        }
        try { look(s.Root); }
        finally { if (moved) ShowPose(s); }
    }

    /// <summary>Time spent here in the last frame, and the most in any frame so far.</summary>
    public double LastFrameMs { get; private set; }
    public double WorstFrameMs { get; private set; }

    /// <param name="view">Its cutaway is followed; null if nothing is ever cut.</param>
    /// <param name="models">Null for <see cref="EntityModels.CreateDefault"/>.</param>
    /// <param name="handOf">
    /// The node in which the agent with an id holds things, such as <see cref="AgentView.Hand"/>, or null if it has none
    /// at the moment. Without this, what is carried is not shown.
    /// </param>
    public void Init(World world, WorldView? view = null, EntityModels? models = null, Func<int, Node3D?>? handOf = null)
    {
        Unsubscribe();
        _world = world;
        _store = world.Entities;
        _view = view;
        _handOf = handOf;
        Models = models ?? EntityModels.CreateDefault();
        // After the characters, whose hands have moved by then, and after whatever decides about the cutaway.
        ProcessPriority = 10;
        _outline = new ShaderMaterial { Shader = new Shader { Code = OutlineShader } };
        _store.Added += OnChanged;
        _store.Removed += OnChanged;
        _store.Moved += OnChanged;
        _store.StateChanged += OnStateChanged;
        _store.Reset += OnReset;
        _reset = true;
    }

    // The events only note what to look at; it is done once per frame, so handlers elsewhere may do what they like in between.
    private void OnChanged(Entity e) => _changed.Add(e.Id);
    private void OnStateChanged(Entity e, string key) => _changed.Add(e.Id);
    private void OnReset() => _reset = true;

    /// <summary>Builds all models anew, for example after another style was chosen.</summary>
    public void Rebuild()
    {
        foreach (var proto in _built.Values) proto.Free();
        _built.Clear();
        _triangles.Clear();
        _reset = true;
    }

    private void Unsubscribe()
    {
        if (_store == null) return;
        _store.Added -= OnChanged;
        _store.Removed -= OnChanged;
        _store.Moved -= OnChanged;
        _store.StateChanged -= OnStateChanged;
        _store.Reset -= OnReset;
    }

    public override void _ExitTree()
    {
        Unsubscribe();
        foreach (var proto in _built.Values) proto.Free();
        _built.Clear();
    }

    public override void _Process(double delta)
    {
        if (_store == null) return;
        long start = Stopwatch.GetTimestamp();
        var cut = _view?.Cut ?? Cutaway.None;
        bool recut = cut != _cut;
        _cut = cut;

        if (_reset)
        {
            // Loading a save replaced every entity: nothing glides from the old state to the new one.
            foreach (var s in _list) s.Root.QueueFree();
            _list.Clear();
            _shown.Clear();
            _changed.Clear();
            _reset = false;
            foreach (var e in _store.All) Add(e);
        }
        else
        {
            if (_changed.Count > 0)
            {
                _work.Clear();
                _work.AddRange(_changed);
                _changed.Clear();
                foreach (int id in _work) Update(id);
            }
            if (recut) foreach (var s in _list) Refresh(s, _store.Get(s.Id)!, false);
            else
            {
                int checks = (_list.Count + CheckEvery - 1) / CheckEvery;
                for (int i = 0; i < checks; i++)
                {
                    if (_next >= _list.Count) _next = 0;
                    var s = _list[_next++];
                    Refresh(s, _store.Get(s.Id)!, false);
                }
            }
        }

        float dt = (float)delta;
        foreach (var s in _list)
        {
            if (s.Moving) Animate(s, dt);
            if (s.Held) Carry(s, dt);
            else if (s.Fly < 1) Fly(s, Now(s), dt);
            else if (s.Shifted) s.Root.Transform = Now(s);
        }
        LastFrameMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        WorstFrameMs = Math.Max(WorstFrameMs, LastFrameMs);
    }

    // ---- in step with the store ----

    private void Update(int id)
    {
        var e = _store.Get(id);
        if (_shown.TryGetValue(id, out var s))
        {
            if (e != null) { Refresh(s, e, false); return; }
            s.Root.QueueFree();
            _shown.Remove(id);
            _list.Remove(s);
        }
        else if (e != null) Add(e);
    }

    private void Add(Entity e)
    {
        var s = new Shown { Id = e.Id, Model = Models.For(e.Def), Root = new Node3D { Name = $"{e.Def.Name}_{e.Id}" }, Placement = e.Placement };
        // Low things need not be measured by the camera several times a second.
        if (e.Def.Size.Y <= 2) IsoCamera.IgnoreHeight(s.Root);
        AddChild(s.Root);
        _shown[e.Id] = s;
        _list.Add(s);
        Refresh(s, e, true);
    }

    /// <summary>Brings everything about one entity up to date. With <paramref name="snap"/> it does not move there but is there.</summary>
    private void Refresh(Shown s, Entity e, bool snap)
    {
        bool moved = e.Placement != s.Placement;
        bool wasVisible = s.Visible;
        var from = s.Root.Transform;
        s.Placement = e.Placement;
        s.Held = e.Placement == EntityPlacement.Held;

        _ground = s.On ?? _world;
        float drawn = Drawn(e, out bool pier);
        var shape = ShapeOf(s, e, drawn);
        if (!ReferenceEquals(shape, s.Shape) && shape != s.Shape) snap |= !Dress(s, shape);

        for (int i = 0; i < s.Goals.Length; i++) s.Goals[i] = s.Model.Motions[i].Goal(e);
        if (snap)
        {
            Array.Copy(s.Goals, s.Values, s.Goals.Length);
            Array.Clear(s.Speeds);
            ShowPose(s);
        }
        s.Moving = !s.Values.AsSpan().SequenceEqual(s.Goals);

        s.Visible = drawn > 0;
        if (s.Held) s.Visible = ShownInHand(e);
        else s.Root.Visible = true;
        s.Body.Visible = s.Visible;
        if (s.Light != null) s.Light.GetParent<Node3D>().Visible = s.Visible || LightsUpRoom(e);
        ShowPier(s, e, pier);

        if (!s.Held && e.Placement is EntityPlacement.Cells or EntityPlacement.Face)
        {
            var place = Stand(e);
            // A model that cannot be cut is squashed instead.
            if (drawn > 0 && !s.Model.CanBeCut && !pier && e.Placement == EntityPlacement.Face && drawn < s.Shape.Size.Y)
                place = place.ScaledLocal(new(1, drawn / s.Shape.Size.Y, 1));
            s.Place = place;
            if (moved && wasVisible && !snap && s.Visible) { s.FlyFrom = from; s.Fly = 0; }
            if (s.Fly >= 1) s.Root.Transform = Now(s);
        }
        else if (moved && wasVisible && !snap && s.Held) { s.FlyFrom = from; s.Fly = 0; }
        else if (moved) s.Fly = 1;
        if (_highlight == s.Id) SetOutline(s, true);
    }

    private EntityShape ShapeOf(Shown s, Entity e, float drawn)
    {
        var def = e.Def;
        bool flat = e.Placement == EntityPlacement.Face && e.Axis == Axis.Y;
        var size = def.FaceMounted
            ? new Vector3(def.Size.X, flat ? def.Size.Z : def.Size.Y, 2 * ChunkMesher.WallHalf)
            : new Vector3(def.Size.X, def.Size.Y, def.Size.Z);
        // What is hidden keeps the shape it had, so that the cut coming and going builds nothing for it.
        float height = !s.Model.CanBeCut || e.Placement == EntityPlacement.Held ? size.Y
            : drawn > 0 ? Mathf.Min(drawn, size.Y) : s.Shape?.Height ?? size.Y;
        Color? tint = e.Get("tint") is { Kind: EntityValueKind.Text } text ? Color.FromString(text.AsText, Colors.Magenta) : null;
        var shape = new EntityShape(def, size, height, Models.StyleOf(e), tint, flat, s.Model.Variant?.Invoke(e, _ground));
        return shape == s.Shape ? s.Shape : shape;
    }

    /// <summary>Gives a node the model for a shape. Returns false if it had none before.</summary>
    private bool Dress(Shown s, EntityShape shape)
    {
        bool had = s.Body != null;
        if (had) { s.Body!.QueueFree(); s.Light?.GetParent().QueueFree(); }
        s.Shape = shape;
        if (s.Model.Shared)
        {
            if (!_built.TryGetValue(shape, out var proto)) _built[shape] = proto = s.Model.Build(shape);
            s.Body = (Node3D)proto.Duplicate();
        }
        else s.Body = s.Model.Build(shape);
        s.Root.AddChild(s.Body);

        var motions = s.Model.Motions;
        s.Parts = new Node3D?[motions.Count];
        for (int i = 0; i < motions.Count; i++)
            s.Parts[i] = motions[i].Part.Length == 0 ? s.Body : s.Body.Name == motions[i].Part ? s.Body : s.Body.GetNodeOrNull<Node3D>(motions[i].Part);
        if (s.Values.Length != motions.Count)
            (s.Values, s.Speeds, s.Goals) = (new float[motions.Count], new float[motions.Count], new float[motions.Count]);

        s.Light = null;
        Gather(s);
        if (s.Light != null)
        {
            var holder = new Node3D();
            s.Root.AddChild(holder);
            s.Light.Owner = null;
            s.Light.Reparent(holder, false);
        }
        ShowPose(s);
        return had;
    }

    /// <summary>Somebody has put parts into the model of an entity or taken some out: from now on those that are there are what is pointed at and outlined.</summary>
    public void PartsChanged(int id)
    {
        if (!_shown.TryGetValue(id, out var s) || s.Body == null) return;
        Gather(s);
        if (_highlight == id) SetOutline(s, true);
    }

    private static void Gather(Shown s)
    {
        s.Meshes.Clear();
        Aabb? bounds = null;
        Collect(s.Body!, Transform3D.Identity);
        s.Bounds = bounds ?? new Aabb();

        void Collect(Node node, Transform3D at)
        {
            if (node is Node3D place && node != s.Body) at *= place.Transform;
            if (node is Light3D light && node.GetParent() == s.Body) s.Light ??= light;
            if (node is MeshInstance3D { Mesh: { } mesh } instance)
            {
                s.Meshes.Add((instance, mesh));
                var box = at * mesh.GetAabb();
                bounds = bounds?.Merge(box) ?? box;
            }
            for (int i = 0, n = node.GetChildCount(); i < n; i++) Collect(node.GetChild(i), at);
        }
    }

    // ---- where things are ----

    private static Transform3D Now(Shown s) => s.Place with { Origin = s.Place.Origin + s.Shift };

    /// <summary>From the space of a model to the world.</summary>
    private Transform3D Stand(Entity e)
    {
        var c = e.Cell;
        var size = e.Def.Size;
        if (e.Placement != EntityPlacement.Face)
        {
            var extent = e.Def.FaceMounted ? new Int3(1, 1, 1) : e.Size;
            float y = e.Def.Climb is { Slopes: true } ? c.Y : Nav.FeetHeight(_ground, c);
            // What one could pick up lies on the snow rather than under it.
            if (e.Def.Carriable && _ground.GetFill(c) is { Amt: > 0 } fill && _ground.Materials[fill.Mat].Kind == MaterialKind.Granular)
                y = Mathf.Max(y, c.Y + fill.Amt / 255f + 0.03f);
            return new Transform3D(new Basis(Vector3.Up, e.Rotation * Mathf.Pi / 2), new Vector3(c.X + extent.X / 2f, y, c.Z + extent.Z / 2f));
        }

        var axis = e.Axis switch { Axis.X => Vector3.Right, Axis.Y => Vector3.Up, _ => Vector3.Back };
        var front = e.Side == FaceSide.Negative ? -axis : axis;
        var up = e.Axis == Axis.Y ? Vector3.Forward : Vector3.Up;
        var at = e.Axis switch
        {
            Axis.X => new Vector3(c.X, c.Y, c.Z + size.X / 2f),
            Axis.Z => new Vector3(c.X + size.X / 2f, c.Y, c.Z),
            _ => new Vector3(c.X + size.X / 2f, c.Y, c.Z + size.Z),
        };
        // Onto the surface of what it is mounted on; a solid block ends right at the face.
        if (e.Side != FaceSide.Both && _ground.GetFace(c, e.Axis) != MaterialTable.Air)
            at += front * (e.Axis != Axis.Y ? ChunkMesher.WallHalf : e.Side == FaceSide.Negative ? ChunkMesher.FloorThickness : 0);
        return new Transform3D(new Basis(up.Cross(front), up, front), at);
    }

    /// <summary>The metres of an entity's height that are to be seen; 0 if it is hidden.</summary>
    /// <param name="pier">It is on a wall that is not drawn there, and needs a piece of it to hang on.</param>
    private float Drawn(Entity e, out bool pier)
    {
        pier = false;
        if (Shows?.Invoke(e) == false) return 0;
        switch (e.Placement)
        {
            case EntityPlacement.Held:
                return e.Def.Size.Y;
            case EntityPlacement.Cells:
            {
                var foot = e.Cell;
                // What an upright cut runs through is shown whole, as in a drawing, and not sliced.
                if (_cut.Front is { } front && front.Hides(foot.X, foot.Z)) foot += new Int3(e.Size.X - 1, 0, e.Size.Z - 1);
                if (_cut.IsHidden(foot)) return 0;
                int rows = 1;
                while (rows < e.Def.Size.Y && !_cut.IsHidden(foot with { Y = foot.Y + rows })) rows++;
                return rows;
            }
            case EntityPlacement.Face when e.Axis == Axis.Y:
                return _cut.IsHidden(e.Cell) ? 0 : e.Def.Size.Z;
            case EntityPlacement.Face:
            {
                bool thin = InThinWall(e);
                float seen = 0;
                for (int y = 0; y < e.Def.Size.Y; y++)
                {
                    var c = e.Cell with { Y = e.Cell.Y + y };
                    if (thin ? _cut.IsWallHidden(c, e.Axis) : _cut.IsHidden(c) || _cut.IsHidden(new FaceRef(c, e.Axis).Opposite)) break;
                    if (thin && _cut.IsWallLow(c, e.Axis)) { seen += ChunkMesher.LowWallHeight; break; }
                    seen++;
                }
                bool lowered = thin && e.Cell.Y < _cut.Y && _cut.IsWallOpen(e.Cell, e.Axis);
                if (!lowered || e.Def.Verbs.Count == 0 || !Models.For(e.Def).KeepsWall) return lowered && e.Side != FaceSide.Both ? 0 : seen;
                // Something to use, too high up on a lowered wall to be seen otherwise.
                if (e.Side == FaceSide.Both && seen > 0) return seen;
                pier = true;
                return e.Def.Size.Y;
            }
            default:
                return 0;
        }
    }

    /// <summary>Is it on or between thin walls, which are lowered, and not on or between solid blocks, which are not?</summary>
    private bool InThinWall(Entity e)
    {
        if (e.Side != FaceSide.Both) return _ground.GetFace(e.Cell, e.Axis) != MaterialTable.Air;
        int width = e.Def.Size.X;
        Int3 Beside(int i) => e.Axis == Axis.X ? e.Cell with { Z = e.Cell.Z + i } : e.Cell with { X = e.Cell.X + i };
        return Wall(Beside(-1)) || Wall(Beside(width)) || Wall(e.Cell with { Y = e.Cell.Y + e.Def.Size.Y }) || Wall(e.Cell + Int3.Down);
        bool Wall(Int3 c) => _ground.GetFace(c, e.Axis) != MaterialTable.Air;
    }

    /// <summary>Is the cell a wall lamp hangs in still to be seen, though the wall is not?</summary>
    private bool LightsUpRoom(Entity e) => e.Placement == EntityPlacement.Face
        && !_cut.IsHidden(e.Side == FaceSide.Negative ? new FaceRef(e.Cell, e.Axis).Opposite : e.Cell);

    /// <summary>The piece of wall left standing behind something that hangs on a lowered wall.</summary>
    private void ShowPier(Shown s, Entity e, bool wanted)
    {
        if (!wanted || !s.Visible)
        {
            s.Pier?.QueueFree();
            s.Pier = null;
            return;
        }
        ushort material = _ground.GetFace(e.Cell, e.Axis);
        if (material == MaterialTable.Air) material = _ground.GetFace(e.Cell + Int3.Down, e.Axis);
        if (material == MaterialTable.Air) return;
        float bottom = _cut.WallY + ChunkMesher.LowWallHeight - 0.02f - e.Cell.Y, top = s.Bounds.End.Y + 0.05f;
        // A thing in the opening itself, like a window, only needs the wall below it.
        if (e.Side == FaceSide.Both) top = 0;
        float width = e.Side == FaceSide.Both ? e.Def.Size.X : s.Bounds.Size.X + 0.10f;
        var shape = (bottom, top, width, material);
        if (s.Pier != null && s.PierShape == shape) return;
        s.Pier?.QueueFree();
        s.Pier = null;
        if (top - bottom < 0.05f) return;
        s.PierShape = shape;

        var def = _ground.Materials[material];
        var color = new Color(def.R, def.G, def.B);
        const float thick = 2 * ChunkMesher.WallHalf;
        var b = new ModelBuilder();
        b.Add(ModelKit.Box(b.Paint(color, 0.9f), new(width, top - bottom, thick), 0.03f, 0.005f), new(0, (top + bottom) / 2, 0));
        if (e.Side != FaceSide.Both)
            b.Add(ModelKit.Box(b.Paint(color.Darkened(0.65f), 0.9f), new(width + 0.002f, 0.012f, thick + 0.002f), 0.03f, 0.002f), new(0, top - 0.004f, 0));
        s.Pier = b.Build("Pier");
        s.Pier.Position = new(0, 0, e.Side == FaceSide.Both ? 0 : -ChunkMesher.WallHalf);
        s.Root.AddChild(s.Pier);
    }

    // ---- in the hand ----

    /// <summary>One thing shows per character; the others it carries are put away.</summary>
    private bool ShownInHand(Entity e) => _store.HeldBy(e.HolderId) is { Count: > 0 } held && held[0] == e;

    private void Carry(Shown s, float dt)
    {
        var hand = s.Visible ? _handOf?.Invoke(_store.Get(s.Id)!.HolderId) : null;
        s.Root.Visible = hand != null && IsInstanceValid(hand) && hand.IsVisibleInTree();
        if (!s.Root.Visible) { s.Fly = 1; return; }

        var turn = Basis.FromEuler(s.Model.HeldTurn * (Mathf.Pi / 180));
        var box = new Transform3D(turn, Vector3.Zero) * s.Bounds;
        float scale = Mathf.Min(1, s.Model.HeldSize / Mathf.Max(box.Size[(int)box.Size.MaxAxisIndex()], 0.01f));
        // The palm is a little below the wrist; the thing hangs from there.
        var top = new Vector3(box.GetCenter().X, box.End.Y, box.GetCenter().Z) * scale;
        var grip = new Transform3D(turn.Scaled(Vector3.One * scale), new Vector3(0, -0.02f, 0.01f) - top);
        Fly(s, GlobalTransform.AffineInverse() * hand!.GlobalTransform * grip, dt);
    }

    private static void Fly(Shown s, Transform3D goal, float dt)
    {
        s.Root.Visible = true;
        if (s.Fly < 1) s.Fly = Mathf.Min(s.Fly + dt / FlySeconds, 1);
        s.Root.Transform = s.Fly >= 1 ? goal : s.FlyFrom.InterpolateWith(goal, Mathf.SmoothStep(0, 1, s.Fly));
    }

    // ---- moving parts ----

    /// <summary>Glides towards the goals. Changing the goal on the way bends the movement instead of breaking it off.</summary>
    private static void Animate(Shown s, float dt)
    {
        bool moving = false;
        for (int i = 0; i < s.Values.Length; i++)
        {
            float off = s.Values[i] - s.Goals[i];
            if (off == 0) continue;
            // A critically damped spring, which is within 1 % after the time given.
            float rate = 6.6f / Mathf.Max(s.Model.Motions[i].Seconds, 0.01f), decay = Mathf.Exp(-rate * dt);
            float push = (s.Speeds[i] + rate * off) * dt;
            s.Speeds[i] = (s.Speeds[i] - rate * push) * decay;
            off = (off + push) * decay;
            if (Mathf.Abs(off) < 0.002f && Mathf.Abs(s.Speeds[i]) < 0.02f) { off = 0; s.Speeds[i] = 0; }
            else moving = true;
            s.Values[i] = s.Goals[i] + off;
            if (s.Parts[i] is { } part) s.Model.Motions[i].Pose(part, s.Values[i], s.Shape);
        }
        s.Moving = moving;
    }

    private static void ShowPose(Shown s)
    {
        for (int i = 0; i < s.Values.Length; i++)
            if (s.Parts[i] is { } part) s.Model.Motions[i].Pose(part, s.Values[i], s.Shape);
    }

    // ---- pointing at things ----

    /// <summary>The entity a ray meets first, as it is drawn, or a small one it passes close by. Things in somebody's hand are left out.</summary>
    /// <param name="direction">Of length 1.</param>
    /// <param name="reach">How far to look, in metres. Walls, ground and snow are in the way in any case, as far as they are drawn.</param>
    public Entity? Pick(Vector3 origin, Vector3 direction, float reach = 600) => Pick(origin, direction, out _, reach);

    /// <param name="nearest">How far away it is; if there is none, how far one can see.</param>
    public Entity? Pick(Vector3 origin, Vector3 direction, out float nearest, float reach = 600)
    {
        Shown? best = null;
        nearest = Pointer.Sight(_world, _cut, origin, direction, reach) + 0.05f;
        foreach (var s in _list)
        {
            if (!s.Visible || s.Held) continue;
            var middle = s.Root.Transform * s.Bounds.GetCenter();
            float along = (middle - origin).Dot(direction), radius = s.Bounds.Size.Length() / 2;
            // A leaf that has swung open reaches out of the bounds of the shut door.
            float room = radius + (s.Model.Motions.Count > 0 ? 0.7f * s.Bounds.Size.X : 0) + PickMargin;
            float off = (origin + direction * along - middle).Length();
            if (off > room || along - room > nearest) continue;

            foreach (var (node, mesh) in s.Meshes)
            {
                if (!node.IsVisibleInTree()) continue;
                if (!_triangles.TryGetValue(mesh, out var triangles)) _triangles[mesh] = triangles = mesh.GenerateTriangleMesh();
                var inverse = node.GlobalTransform.AffineInverse();
                using var hit = triangles.IntersectRay(inverse * origin, (inverse.Basis * direction).Normalized());
                if (hit.Count == 0) continue;
                float distance = (node.GlobalTransform * hit["position"].AsVector3() - origin).Dot(direction);
                if (distance < nearest) (best, nearest) = (s, distance);
            }
            if (radius < 0.4f && off < radius * 0.5f + PickMargin && along - radius < nearest) (best, nearest) = (s, along - radius);
        }
        return best == null ? null : _store.Get(best.Id);
    }

    /// <summary>The id of an entity to draw an outline around, or null for none.</summary>
    public int? Highlight
    {
        get => _highlight;
        set
        {
            if (value == _highlight) return;
            if (_highlight is { } old && _shown.TryGetValue(old, out var before)) SetOutline(before, false);
            _highlight = value;
            if (value is { } id && _shown.TryGetValue(id, out var s)) SetOutline(s, true);
        }
    }

    private void SetOutline(Shown s, bool on)
    {
        foreach (var (node, _) in s.Meshes)
        {
            var now = node.MaterialOverlay;
            Material? under = null;
            bool ours = now != null && (now == _outline || _covered.TryGetValue(now, out under));
            if (on && !ours) node.MaterialOverlay = Over(now);
            else if (!on && ours) node.MaterialOverlay = under;
        }
    }

    /// <summary>The outline together with what covers a mesh already, soot for instance, which is there alone again afterwards.</summary>
    private Material Over(Material? cover)
    {
        if (cover == null) return _outline;
        foreach (var (both, under) in _covered)
            if (under == cover) return both;
        var made = (Material)cover.Duplicate();
        made.NextPass = _outline;
        _covered.Add(made, cover);
        return made;
    }

    /// <summary>The colour of the outline.</summary>
    public Color HighlightColor
    {
        set => _outline.SetShaderParameter("colour", value);
    }

    /// <summary>How wide the outline is, in pixels.</summary>
    public float HighlightWidth
    {
        set => _outline.SetShaderParameter("wide", value);
    }

    private const string OutlineShader = """
        shader_type spatial;
        render_mode unshaded, fog_disabled, shadows_disabled, cull_front;
        uniform vec3 colour : source_color = vec3(1.0, 0.86, 0.35);
        uniform float wide = 3.0;
        void vertex() {
            // As many pixels wide at any zoom.
            float pixel = 2.0 / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
            VERTEX += normalize(NORMAL) * wide * pixel;
        }
        void fragment() { ALBEDO = colour; }
        """;
}
