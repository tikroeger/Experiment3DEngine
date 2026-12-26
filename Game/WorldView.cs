using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Godot;
using Sim;

/// <summary>
/// Keeps the meshes in step with the Sim world: one per chunk for structure and one
/// for fill, so that moving snow or water does not rebuild the buildings. Work is
/// spread over frames, nearest to the camera first.
/// </summary>
public partial class WorldView : Node3D
{
    /// <summary>Time spent on rebuilding per frame; what does not fit waits for the next one.</summary>
    private const double BudgetMs = 3;
    /// <summary>The same right after the cutaway changed, when a slow reaction would be seen.</summary>
    private const double CutBudgetMs = 12;
    /// <summary>A chunk's fill is rebuilt at most this often while it keeps changing.</summary>
    private const double FillInterval = 0.1;
    /// <summary>A chunk waiting for one second is treated as if it were this many metres nearer.</summary>
    private const float MetresPerSecondWaiting = 40f;

    private sealed class ChunkView
    {
        public MeshInstance3D? Structure, Fill;
        /// <summary>Of the fill that is shown, see <see cref="MeshData.Fingerprint"/>.</summary>
        public ulong FillShown;
        /// <summary>What still has to be rebuilt, and since when.</summary>
        public DirtyKind Pending;
        public double Since;
        public double FillBuilt = double.NegativeInfinity, StructureBuilt = double.NegativeInfinity;
    }

    private readonly Dictionary<Int3, ChunkView> _chunks = new();
    private readonly HashSet<Int3> _pending = new(), _urgent = new();
    private readonly List<(float Rank, Int3 Chunk)> _order = new();
    /// <summary>Fill is redrawn all the time while it moves, so its mesh is built in the same memory every time.</summary>
    private readonly MeshData _fill = new();
    private Color[] _colors = Array.Empty<Color>();
    private Material _material = null!;
    private World _world = null!;
    private MeshTracker _tracker = null!;
    private double _time;
    private bool _first = true, _cutChanged, _cutJustChanged;

    /// <summary>For measuring: the chunks rebuilt in the last frame, and the time that and finding them took.</summary>
    public int LastRebuilt { get; private set; }
    public double LastFrameMs { get; private set; }
    /// <summary>Was that because the cutaway had changed, and was it the first frame of it?</summary>
    public bool LastRecut { get; private set; }
    public bool LastRecutBegan { get; private set; }
    private double _recutMs;

    /// <summary>What is hidden at the moment. Pass it to <see cref="GridRaycast"/> so that clicks hit what is drawn.</summary>
    public Cutaway Cut { get; private set; } = Cutaway.None;

    /// <summary>
    /// The level from which on things are hidden. This may hold for one building only: to find
    /// out whether something is drawn, ask <see cref="IsHidden"/>.
    /// </summary>
    public int CutY => Cut.Y;

    /// <summary>The box around the building that is cut and its lowered walls, for callers that keep it apart from <see cref="CutY"/>.</summary>
    public WallCut WallCut => Cut.Walls;

    /// <summary>Is this cell hidden by the cutaway, so that whoever stands in it should not be drawn either?</summary>
    public bool IsHidden(Int3 cell) => Cut.IsHidden(cell);

    public void Init(World world)
    {
        _world = world;
        _material = SurfaceLook.Create(world.Materials);
        _tracker = new MeshTracker(world);
        _world.MarkAllDirty();
    }

    public override void _ExitTree() => _tracker.Dispose();

    /// <summary>Changes what is hidden. Cheap to call every frame: only a different cut rebuilds anything.</summary>
    public void SetCut(Cutaway cut)
    {
        if (cut == Cut) return;
        long start = Stopwatch.GetTimestamp();
        if (_tracker.Recut(Cut, cut)) _cutChanged = _cutJustChanged = true;
        Cut = cut;
        (_material as ShaderMaterial)?.SetShaderParameter("storey_cut", cut.Front is { } front ? front.Across == Axis.X ? new Vector4(1, 0, 0, front.At) : new Vector4(0, 0, 1, front.At) : Vector4.Zero);
        _recutMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    /// <summary>
    /// Leave the outer walls at the back of an opened building standing, as seen by the current camera, and lower only
    /// those that would hide something. False lowers all of them.
    /// </summary>
    public bool WallsByView { get; set; } = true;

    private ViewSide _side = ViewSide.Any;

    /// <summary>From where the current camera looks, see <see cref="ViewSides.Follow"/>.</summary>
    private ViewSide Side()
    {
        if (GetViewport().GetCamera3D() is not { } camera) return ViewSide.Any;
        var back = camera.GlobalBasis.Z;
        return _side = _side.Follow(back.X, back.Z);
    }

    // The building around the character, remembered because finding it means walking through all its cells.
    private (Int3 Cell, Cutaway Cut)? _opened;

    /// <summary>
    /// Opens the building someone standing in <paramref name="cell"/> is in, see <see cref="Cutaway.Around"/>.
    /// Cheap to call every frame: the building is only looked at again when the cell or any structure changes, and its
    /// walls are only redrawn when the camera has turned past an axis.
    /// </summary>
    /// <param name="lowWalls">Lower the walls that hide something, see <see cref="WallsByView"/>; false leaves all of them up.</param>
    /// <returns>The box around the open building and its floor, for <see cref="LookRig.Indoors"/>.</returns>
    public WallCut OpenBuildingAround(Int3 cell, bool lowWalls = true)
    {
        if (_opened is not { } opened || opened.Cell != cell) _opened = opened = (cell, Cutaway.Around(_world, cell));
        SetCut(!lowWalls ? opened.Cut with { WallY = int.MaxValue } : WallsByView ? opened.Cut with { Side = Side() } : opened.Cut);
        return opened.Cut.Walls;
    }

    /// <summary>
    /// Cuts the world open upright in front of someone, so that one sees all floors behind the plane at once. Cheap to call every
    /// frame: a step of theirs only redraws the columns between the old plane and the new one.
    /// </summary>
    /// <param name="across">The axis the plane stands across, see <see cref="Section"/>. Null: the shorter one of the building they are in, so that one looks along its length; outdoors Z.</param>
    public void OpenInFrontOf(Int3 cell, Axis? across = null)
    {
        if (across == null)
        {
            if (_opened is not { } opened || opened.Cell != cell) _opened = opened = (cell, Cutaway.Around(_world, cell));
            across = opened.Cut.Area is { } a && a.MaxX - a.MinX < a.MaxZ - a.MinZ ? Axis.X : Axis.Z;
        }
        SetCut(Cutaway.None with { Front = Section.Before(cell, across.Value, Side()) });
    }

    /// <summary>The same with the plane at the near end of a room: its wall is gone, and all that is in it stays. To look at a hall as a whole.</summary>
    /// <param name="room">The columns inside, without walls built of blocks.</param>
    /// <param name="across">Null: the shorter axis of the room.</param>
    public void OpenRoom(Footprint room, Axis? across = null) =>
        SetCut(Cutaway.None with { Front = Section.AtNearEnd(room, across ?? (room.MaxX - room.MinX < room.MaxZ - room.MinZ ? Axis.X : Axis.Z), Side()) });

    /// <summary>
    /// Lets one storey stand out: walls and floors of the others step back, and where the world is cut open upright a line of brass runs along its floor. Things and people
    /// are drawn as ever. Null for all alike. It goes over softly from one to the next.
    /// </summary>
    /// <param name="storey">From the height people stand at to that of the floor above.</param>
    /// <param name="building">What the storeys belong to, with a cell around it for its walls; all else stays as it is. The whole world if left out.</param>
    public void Accent((float From, float To)? storey, Footprint? building = null)
    {
        _accent = storey;
        if (storey == null || building == _accentIn) return;
        _accentIn = building;
        (_material as ShaderMaterial)?.SetShaderParameter("storey_in", building is { } b ? new Vector4(b.MinX - 1, b.MinZ - 1, b.MaxX + 2, b.MaxZ + 2) : new Vector4(-1e6f, -1e6f, 1e6f, 1e6f));
        _accented = Vector3.Zero; // in another building it comes up anew
    }

    private Footprint? _accentIn;

    private (float From, float To)? _accent;
    private Vector3 _accented;

    private void ShowAccent(float delta)
    {
        var goal = _accent is { } a ? new Vector3(a.From, a.To, 1) : _accented with { Z = 0 };
        if (goal == _accented) return;
        // The first one comes up where it is and does not travel there from the ground.
        if (_accented.Z == 0) _accented = goal with { Z = 0 };
        _accented = _accented.DistanceTo(goal) < 0.01f ? goal : _accented.Lerp(goal, 1 - Mathf.Exp(-9 * delta));
        (_material as ShaderMaterial)?.SetShaderParameter("storey", _accented);
    }

    /// <summary>
    /// Hides everything at or above a level: within the box of <paramref name="wallCut"/>, whose
    /// walls are lowered too, or in the whole world without one.
    /// </summary>
    public void SetCut(int cutY, WallCut? wallCut = null) => SetCut(Cutaway.From(cutY, wallCut));

    /// <summary>The time in seconds that <see cref="IsCurrent"/> goes by.</summary>
    public double Now => _time;

    /// <summary>
    /// Do the meshes around these cells show the world as it was at a time, or later? For views that draw something themselves
    /// until it is part of the world, or from when it no longer is. To be asked after this node's turn in the frame.
    /// </summary>
    /// <param name="kind">The meshes asked about: blocks and walls, loose fill, or both.</param>
    public bool IsCurrent(Int3 min, Int3 max, double since, DirtyKind kind = DirtyKind.All)
    {
        Int3 a = World.ChunkOf(min), b = World.ChunkOf(max);
        for (int y = a.Y; y <= b.Y; y++)
        for (int z = a.Z; z <= b.Z; z++)
        for (int x = a.X; x <= b.X; x++)
        {
            if (!_chunks.TryGetValue(new Int3(x, y, z), out var view)) continue;
            if ((view.Pending & kind & DirtyKind.Structure) != 0 && view.StructureBuilt <= since) return false;
            if ((view.Pending & kind & DirtyKind.Fill) != 0 && view.FillBuilt <= since) return false;
        }
        return true;
    }

    /// <summary>Rebuilds what is out of date around these cells in the next frame, before anything else and whatever it costs.</summary>
    public void Hurry(Int3 min, Int3 max)
    {
        Int3 a = World.ChunkOf(min), b = World.ChunkOf(max);
        for (int y = a.Y; y <= b.Y; y++)
        for (int z = a.Z; z <= b.Z; z++)
        for (int x = a.X; x <= b.X; x++)
            _urgent.Add(new Int3(x, y, z));
    }

    private void Request(Int3 cc, DirtyKind kind)
    {
        if (!_chunks.TryGetValue(cc, out var view)) _chunks[cc] = view = new ChunkView();
        if (view.Pending == default) view.Since = _time;
        view.Pending |= kind;
        _pending.Add(cc);
    }

    public override void _Process(double delta)
    {
        ShowAccent((float)delta);
        long start = Stopwatch.GetTimestamp();
        (LastRecut, LastRecutBegan, _cutJustChanged) = (_cutChanged, _cutJustChanged, false);
        LastRebuilt = Work(delta);
        LastFrameMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds + _recutMs;
        _recutMs = 0;
    }

    /// <summary>Rebuilds what the budget allows and returns how many chunks that were.</summary>
    private int Work(double delta)
    {
        _time += delta;
        foreach (var (cc, kind) in _tracker.Take())
        {
            Request(cc, kind);
            if ((kind & DirtyKind.Structure) != 0) _opened = null;
        }
        if (_pending.Count == 0)
        {
            _urgent.Clear();
            return 0;
        }

        var focus = Focus();
        _order.Clear();
        foreach (var cc in _pending)
        {
            var view = _chunks[cc];
            if (_urgent.Contains(cc))
            {
                _order.Add((float.NegativeInfinity, cc));
                continue;
            }
            if (view.Pending == DirtyKind.Fill && _time - view.FillBuilt < FillInterval) continue;
            var centre = new Vector3(cc.X + 0.5f, cc.Y + 0.5f, cc.Z + 0.5f) * Chunk.Size;
            _order.Add((centre.DistanceTo(focus) - (float)(_time - view.Since) * MetresPerSecondWaiting, cc));
        }
        _urgent.Clear();
        _order.Sort(static (a, b) => a.Rank.CompareTo(b.Rank));

        // The first frame shows the whole world at once.
        double budget = _first ? double.PositiveInfinity : _cutChanged ? CutBudgetMs : BudgetMs;
        long start = Stopwatch.GetTimestamp();
        int done = 0;
        while (done < _order.Count && (done == 0 || _order[done].Rank == float.NegativeInfinity || Stopwatch.GetElapsedTime(start).TotalMilliseconds < budget))
            Rebuild(_order[done++].Chunk);
        _first = false;
        if (done == _order.Count) _cutChanged = false;
        return done;
    }

    /// <summary>The point the player is looking at.</summary>
    private Vector3 Focus() => GetViewport().GetCamera3D() switch
    {
        IsoCamera iso => iso.Target,
        { } camera => camera.GlobalPosition,
        _ => Vector3.Zero,
    };

    private void Rebuild(Int3 cc)
    {
        var view = _chunks[cc];
        if ((view.Pending & DirtyKind.Structure) != 0)
        {
            view.Structure = Show(view.Structure, ChunkMesher.BuildStructure(_world, cc, Cut), cc, "Structure");
            view.StructureBuilt = _time;
        }
        if ((view.Pending & DirtyKind.Fill) != 0)
        {
            ChunkMesher.BuildFill(_fill, _world, cc, Cut, skirts: true);
            // Much of what is asked for looks as before: the change was near, but not near enough.
            ulong print = _fill.Fingerprint();
            if (view.Fill == null || print != view.FillShown) view.Fill = Show(view.Fill, _fill, cc, "Fill", loose: true);
            view.FillShown = print;
            view.FillBuilt = _time;
        }
        view.Pending = default;
        _pending.Remove(cc);
        if (!_world.Chunks.ContainsKey(cc)) _chunks.Remove(cc);
    }

    /// <summary>
    /// The mesh of each instance, held until another takes its place and then let go of here. Otherwise the garbage collector does that on a thread of its own, now and then
    /// just while Godot swaps it ("Handle is not initialized").
    /// </summary>
    private readonly Dictionary<MeshInstance3D, ArrayMesh> _shown = new();

    /// <summary>The layer of what lies loose, so that marks on a floor can leave out the ash that has fallen on it.</summary>
    public const uint LooseLayer = 1 << 1;

    /// <summary>Puts new geometry into a mesh instance, creating or removing it as needed.</summary>
    private MeshInstance3D? Show(MeshInstance3D? instance, MeshData data, Int3 cc, string name, bool loose = false)
    {
        ArrayMesh? old = null;
        if (instance != null) _shown.Remove(instance, out old);
        if (MeshOf(data, loose) is not { } mesh)
        {
            if (instance != null)
            {
                instance.Mesh = null;
                instance.QueueFree();
            }
            old?.Dispose();
            return null;
        }
        if (instance == null)
        {
            instance = new MeshInstance3D { Name = $"{name}_{cc.X}_{cc.Y}_{cc.Z}", Layers = loose ? LooseLayer : 1 };
            AddChild(instance);
        }
        instance.Mesh = mesh;
        old?.Dispose();
        _shown.Add(instance, mesh);
        return instance;
    }

    /// <summary>A mesh from the mesher, with the material of the world. Null if it is empty.</summary>
    /// <param name="loose">Snow, sand, water and the like: it lies there fresh and is never worn or dirty.</param>
    public ArrayMesh? MeshOf(MeshData data, bool loose = false)
    {
        if (data.Indices.Count == 0) return null;
        int vertexCount = data.VertexCount;
        if (_colors.Length < vertexCount) _colors = new Color[Math.Max(vertexCount, 2 * _colors.Length)];
        var rgb = CollectionsMarshal.AsSpan(data.Colors);
        for (int i = 0, k = 0; i < vertexCount; i++, k += 3) _colors[i] = new Color(rgb[k], rgb[k + 1], rgb[k + 2], loose ? 1f : 0.9f);
        // The alpha tells the shader more: full on what is loose, less at the foot of what stands on ground, none on a section.
        foreach (int first in data.Feet) _colors[first].A = _colors[first + 1].A = 0.6f;
        foreach (int first in data.Slices)
            for (int i = first; i < first + 4; i++) _colors[i].A = 0;

        // Godot copies what it is given.
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays.Put(Mesh.ArrayType.Vertex, Variant.CreateFrom(MemoryMarshal.Cast<float, Vector3>(CollectionsMarshal.AsSpan(data.Positions))));
        arrays.Put(Mesh.ArrayType.Normal, Variant.CreateFrom(MemoryMarshal.Cast<float, Vector3>(CollectionsMarshal.AsSpan(data.Normals))));
        arrays.Put(Mesh.ArrayType.Color, Variant.CreateFrom(_colors.AsSpan(0, vertexCount)));
        arrays.Put(Mesh.ArrayType.Index, Variant.CreateFrom(CollectionsMarshal.AsSpan(data.Indices)));

        var mesh = new ArrayMesh();
        mesh.AddTriangles(arrays);
        mesh.SurfaceSetMaterial(0, _material);
        return mesh;
    }
}
